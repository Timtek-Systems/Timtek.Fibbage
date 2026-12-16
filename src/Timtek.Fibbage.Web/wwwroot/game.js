"use strict";

const byId = id => document.getElementById(id);
const connectionEndpoints = byId("connection").dataset;
const connection = new signalR.HubConnectionBuilder()
    .withUrl(connectionEndpoints.gameEndpoint)
    .withAutomaticReconnect([0, 1000, 3000, 5000])
    .build();

const phaseLabels = {
    Question: "Question preview",
    Writing: "Write your bluff",
    Voting: "Vote for the truth",
    Reveal: "Round results",
    Intermission: "Next round soon"
};
let state;
let dirty = false;
let refreshTask;
let actionPending = false;
let savingRounds = false;
let requestedRounds;
const packInputs = new Map();
let countdown = null;
let answerSignature;
let roundNumber;
let connecting = false;
let roomUnavailable = false;
let retryTimer;
let retryDelay = 1000;

function show(id, visible) {
    byId(id).hidden = !visible;
}

function text(id, value) {
    byId(id).textContent = value;
}

function showError(message) {
    text("error", message);
    show("error", Boolean(message));
}

function connectionStatus(message) {
    text("connection", message);
    show("connection", Boolean(message));
}

function renderTimer() {
    const remaining = countdown === null ? null : Math.max(0, countdown.endsAt - performance.now());
    const seconds = remaining === null ? null : Math.ceil(remaining / 1000);
    const inLobby = state?.phase === "Lobby";
    if (countdown?.progress) {
        countdown.progress.value = Math.min(countdown.progress.max, remaining);
    }
    const ready = byId("ready");
    const pending = inLobby && ready.dataset.pending === "true";
    const urgent = pending && seconds !== null && seconds > 0 && seconds <= 60;
    if (ready.dataset.urgent !== String(urgent)) ready.dataset.urgent = String(urgent);
    const readout = byId(inLobby ? "lobby-timer" : "timer");
    const label = seconds === null ? "" : formatCountdown(seconds);
    if (readout.textContent !== label) readout.textContent = label;
    if (inLobby) {
        const readyLabel = urgent ? "Mark ready — game starts soon" : pending ? "Mark ready" : "Mark not ready";
        if (ready.textContent !== readyLabel) ready.textContent = readyLabel;
    }
}

function updateCountdown(view) {
    const inLobby = view.phase === "Lobby";
    const deadline = Date.parse(inLobby ? view.scheduledStart?.startsAtUtc : view.deadlineUtc);
    const serverTime = Date.parse(view.serverUtc);
    const duration = deadline - Date.parse(view.countdownStartedUtc);
    const timed = Number.isFinite(deadline - serverTime);
    const showProgress = timed && duration > 0;
    show("lobby-progress", inLobby && showProgress);
    show("round-progress", !inLobby && showProgress);
    const progress = showProgress ? byId(inLobby ? "lobby-progress" : "round-progress") : null;
    if (progress) progress.max = duration;
    countdown = timed ? { endsAt: performance.now() + deadline - serverTime, progress } : null;
    renderTimer();
}

function formatCountdown(seconds) {
    if (seconds < 60) return `${seconds}s`;
    const remaining = String(seconds % 60).padStart(2, "0");
    const minutes = Math.floor(seconds / 60);
    if (minutes < 60) return `${minutes}m ${remaining}s`;
    const hours = Math.floor(minutes / 60);
    const minutesPart = String(minutes % 60).padStart(2, "0");
    return `${hours}h ${minutesPart}m ${remaining}s`;
}

function item(content) {
    const element = document.createElement("li");
    element.textContent = content;
    return element;
}

function renderAnswers(view) {
    show("answers", view.answers.length > 0);
    const signature = JSON.stringify([view.phase, view.roundNumber, view.correctAnswerId, view.answers]);
    if (signature === answerSignature) return;
    answerSignature = signature;

    const names = new Map(view.players.map(player => [player.id, player.name]));
    const entries = view.answers.map(answer => {
        if (view.phase === "Voting") {
            const button = document.createElement("button");
            button.type = "button";
            button.className = "secondary";
            button.textContent = answer.text;
            button.disabled = !answer.canVote;
            button.addEventListener("click", () => submit("CastVote", view.roundNumber, answer.id));
            const entry = item("");
            entry.append(button);
            return entry;
        }

        if (answer.id === view.correctAnswerId) {
            const entry = item(`Truth: ${answer.text}`);
            entry.className = "truth";
            return entry;
        }

        const authors = answer.authorIds.map(id => names.get(id)).join(", ");
        const entry = item(`Bluff: ${answer.text} — by ${authors}`);
        entry.className = "bluff";
        return entry;
    });
    byId("answers").replaceChildren(...entries);
}

function renderStandings(view, finished) {
    text("standings-title", finished ? "Final leaderboard" : view.phase === "Lobby" ? "Lobby players" : "Scores");
    const entries = view.players.map(player => {
        const label = player.id === view.you ? `${player.name} (you)` : player.name;
        if (view.phase === "Lobby") {
            const status = !player.online ? "away" : player.ready ? "ready" : "not ready";
            return item(`${label}${player.id === view.host ? " · host" : ""} · ${status}`);
        }

        const points = player.roundPoints;
        const delta = points ? ` (${points > 0 ? "+" : ""}${points.toLocaleString()})` : "";
        const entry = item(`${label} — ${player.score.toLocaleString()}${delta}`);
        if (player.inputComplete && (view.phase === "Writing" || view.phase === "Voting")) {
            const check = document.createElement("span");
            const status = view.phase === "Writing" ? "Bluff submitted" : "Vote recorded";
            check.className = "player-complete";
            check.textContent = "✓";
            check.title = status;
            check.setAttribute("role", "img");
            check.setAttribute("aria-label", status);
            entry.append(check);
        }
        if (finished) {
            entry.value = player.finalRank;
            if (player.scoreTieBreak) {
                const tieBreak = document.createElement("small");
                tieBreak.textContent = player.scoreTieBreak;
                entry.append(tieBreak);
            }
            const details = document.createElement("small");
            const best = player.bestBluff ? ` · Best bluff: ${player.bestBluff} (${player.bestBluffVotes})` : "";
            details.textContent = `${player.correct} correct · ${player.fooled} fooled${best}`;
            entry.append(details);
        }
        return entry;
    });
    byId("players").replaceChildren(...entries);
}

function renderHostControls(view, me, host) {
    const owner = view.players.find(player => player.id === view.hostOwnerId);
    const activeHost = view.players.find(player => player.id === view.host);
    const graceSeconds = view.hostGraceDeadlineUtc
        ? Math.max(0, Math.ceil((Date.parse(view.hostGraceDeadlineUtc) - Date.parse(view.serverUtc)) / 1000))
        : null;
    const hostStatus = owner && !owner.online
        ? view.host === owner.id
            ? `Host controls are reserved for ${owner.name} while they reconnect${graceSeconds === null ? "" : ` (${graceSeconds}s)`}.`
            : `${activeHost?.name ?? "Another player"} is acting host. ${owner.name} will regain host controls when they reconnect.`
        : "";
    text("host-status", hostStatus);
    show("host-status", Boolean(hostStatus));

    const candidates = view.players.filter(player => player.online && player.id !== view.you);
    const select = byId("host-target");
    const currentTarget = select.value ?? "";
    const optionIds = Array.from(select.options ?? [], option => option.value);
    if (JSON.stringify(optionIds) !== JSON.stringify(candidates.map(player => player.id))) {
        const options = candidates.map(player => {
            const option = document.createElement("option");
            option.value = player.id;
            option.textContent = player.name;
            return option;
        });
        select.replaceChildren(...options);
        if (candidates.some(player => player.id === currentTarget)) select.value = currentTarget;
    }

    show("host-controls", Boolean(me) && Boolean(host));
    select.disabled = actionPending || candidates.length === 0;
    byId("transfer-host").disabled = actionPending || candidates.length === 0;
    byId("relinquish-host").disabled = actionPending || candidates.length === 0;
}

function updateLobbyControls() {
    byId("round-count").disabled = actionPending && !savingRounds;
    byId("question-packs").disabled = actionPending || savingRounds;
    byId("start").disabled = actionPending || savingRounds || state?.playersNeededToStart > 0;
    byId("schedule-start").disabled = actionPending || savingRounds;
}

function renderPackOptions(packs, counts) {
    for (const pack of packs) {
        let input = packInputs.get(pack.id);
        if (!input) {
            input = document.createElement("input");
            input.type = "checkbox";
            input.addEventListener("change", async () => {
                await submit("SetPackEnabled", pack.id, input.checked);
                const current = state.questionPacks.find(option => option.id === pack.id);
                if (current) input.checked = current.enabled;
            });
            const label = document.createElement("label");
            const count = counts?.[pack.id];
            label.append(input, count === undefined ? pack.name : `${pack.name} (${count})`);
            byId("pack-options").append(label);
            packInputs.set(pack.id, input);
        }
        input.checked = pack.enabled;
    }
}

function renderLobby(view, me, host) {
    const schedule = view.scheduledStart;
    const needed = view.playersNeededToStart;
    const lobbyMessage = needed
        ? `Waiting for ${needed} more ${needed === 1 ? "player" : "players"} to be ready.`
        : schedule ? "Enough players are ready for the scheduled start."
        : host ? "Start when your group is ready." : "Waiting for the host to start.";
    const missed = view.scheduledStartMissed ? "The game didn't start because fewer than three connected players were ready. " : "";
    text("lobby-message", missed + lobbyMessage);
    byId("ready").dataset.pending = String(Boolean(me && !me.ready));
    const roundLabel = view.totalRounds === 1 ? "1 round" : `${view.totalRounds} rounds`;
    text("lobby-round-count", `Planned game: ${roundLabel}`);
    const enabledPacks = view.questionPacks.filter(pack => pack.enabled).map(pack => pack.name);
    text("lobby-pack-summary", `Enabled packs: ${enabledPacks.join(", ")}`);
    if (host) renderPackOptions(view.questionPacks, view.questionPackCounts);
    if (!savingRounds) byId("round-count").value = String(view.totalRounds);
    updateLobbyControls();
    show("scheduled-start", Boolean(schedule));
    show("cancel-start", Boolean(schedule));
    if (schedule) {
        const startsAt = new Date(schedule.startsAtUtc);
        const localTime = startsAt.toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" });
        text("scheduled-start-details", `Scheduled for ${localTime}`);
    }
}

function render(view) {
    state = view;
    const inLobby = view.phase === "Lobby";
    const finished = view.phase === "Finished";
    const me = view.players.find(player => player.id === view.you);
    const host = me && me.id === view.host;
    show("join", !me && inLobby);
    show("recover-seat", !me);
    show("seat-recovery", Boolean(me));
    show("lobby", Boolean(me) && inLobby);
    show("round", Boolean(me) && !inLobby && !finished);
    show("standings", view.players.length > 0);
    show("question-packs", Boolean(host) && inLobby);
    show("start-form", Boolean(host) && inLobby);
    show("schedule-form", Boolean(host) && inLobby);
    show("reset", Boolean(host) && finished);
    renderHostControls(view, me, host);

    if (!me && !inLobby) connectionStatus("A game is in progress. You can join when the lobby reopens.");
    else connectionStatus("");

    if (inLobby) renderLobby(view, me, host);

    if (roundNumber !== view.roundNumber) {
        roundNumber = view.roundNumber;
        byId("bluff").value = "";
    }

    text("round-number", `Round ${view.roundNumber} of ${view.totalRounds}`);
    const round = byId("round");
    if (round.dataset.phase !== view.phase) {
        round.dataset.phase = view.phase;
        text("phase", phaseLabels[view.phase] ?? "");
    }
    text("category", view.category ?? "");
    text("prompt", view.prompt ?? "");
    updateCountdown(view);

    const writing = view.phase === "Writing";
    show("bluff-form", writing && !view.submitted);
    const waiting = writing && view.submitted ? "Answer submitted. Waiting for the other players."
        : view.phase === "Voting" && view.voted ? "Vote recorded. Waiting for the reveal."
        : "";
    text("waiting", waiting);
    show("waiting", Boolean(waiting));
    renderAnswers(view);
    text("explanation", view.explanation ?? "");
    show("explanation", Boolean(view.explanation));

    const names = new Map(view.players.map(player => [player.id, player.name]));
    const answers = new Map(view.answers.map(answer => [answer.id, answer.text]));
    const choices = view.choices.map(choice => item(choice.answerId
        ? `${names.get(choice.playerId)} voted for ${answers.get(choice.answerId)}`
        : `${names.get(choice.playerId)} abstained`));
    byId("choices").replaceChildren(...choices);
    show("choices", choices.length > 0);
    renderStandings(view, finished);
}

function refresh() {
    dirty = true;
    refreshTask ??= Promise.resolve().then(readUpdates);
    return refreshTask;
}

async function readUpdates() {
    try {
        while (dirty && connection.state === signalR.HubConnectionState.Connected) {
            dirty = false;
            const view = await connection.invoke("GetState");
            if (connection.state === signalR.HubConnectionState.Connected) render(view);
        }
    } catch (error) {
        if (connection.state === signalR.HubConnectionState.Connected) {
            console.error(error);
            connectionStatus("Couldn't load the room. Refresh the page to retry.");
        }
    } finally {
        refreshTask = undefined;
    }
}

async function submit(method, ...args) {
    if (actionPending) return;
    if (connection.state !== signalR.HubConnectionState.Connected) {
        showError("You're disconnected. Wait for reconnection and try again.");
        return;
    }

    actionPending = true;
    updateLobbyControls();
    showError("");
    try {
        const error = await connection.invoke(method, ...args);
        if (error) showError(error);
        await refresh();
    } catch (error) {
        console.error(error);
        showError("The server couldn't confirm that action. Check the game state before retrying.");
        await refresh();
    } finally {
        actionPending = false;
        updateLobbyControls();
    }
}

function handleForm(id, action) {
    byId(id).addEventListener("submit", event => {
        event.preventDefault();
        void action();
    });
}

function scheduleStart() {
    const startsAt = new Date(byId("start-time").value);
    if (Number.isNaN(startsAt.getTime())) {
        showError("Choose a valid date and time.");
        return;
    }

    const startsAtUtc = startsAt.toISOString();
    return submit("ScheduleStart", startsAtUtc);
}

async function changeRoundCount() {
    const roundCount = byId("round-count");
    requestedRounds = Number(roundCount.value);
    if (savingRounds) return;

    savingRounds = true;
    try {
        while (requestedRounds !== undefined && state.phase === "Lobby" && state.you === state.host) {
            const rounds = requestedRounds;
            requestedRounds = undefined;
            await submit("SetRounds", rounds);
        }
    } finally {
        savingRounds = false;
        requestedRounds = undefined;
        roundCount.value = String(state.totalRounds);
        updateLobbyControls();
    }
}

async function copyInvite() {
    const link = byId("invite-url");
    if (navigator.clipboard) {
        try {
            await navigator.clipboard.writeText(link.value);
            reportInviteCopy("Join link copied.");
            return;
        } catch (error) {
            console.warn(error);
        }
    }

    // The Clipboard API is not available on plain HTTP LAN addresses.
    link.focus();
    link.select();
    const copied = document.execCommand?.("copy");
    reportInviteCopy(copied ? "Join link copied." : "Link selected. Copy it using your browser's copy command.");
}

function reportInviteCopy(message) {
    text("invite-status", message);
    show("invite-status", true);
}

async function copyInviteQr() {
    const image = byId("invite-qr-image");
    if (navigator.clipboard?.write && typeof ClipboardItem !== "undefined") {
        try {
            const png = fetch(image.src).then(response => response.blob());
            await navigator.clipboard.write([new ClipboardItem({ "image/png": png })]);
            reportInviteCopy("QR code copied.");
            return;
        } catch (error) {
            console.warn(error);
        }
    }

    if (copyInviteAsHtml(image.outerHTML, byId("invite-url").value)) {
        reportInviteCopy("Invite copied. If it pastes as a link, use your browser's Copy image command for the QR code.");
    } else {
        reportInviteCopy("Couldn't copy the QR code. Use your browser's Copy image command, or copy the join link.");
    }
}

async function copyTeamsInvite() {
    const url = byId("invite-url").value;
    const qr = byId("invite-qr-image");
    const link = document.createElement("a");
    link.href = url;
    link.textContent = url;
    const introduction = "Play Fibbage - the network bluffing game. Works in any web browser.";
    const html = qr
        ? `<div>${introduction}</div><div>Desktop: ${link.outerHTML}</div><div>Phone: ${qr.outerHTML}</div>`
        : `<div>${introduction}</div><div>Join: ${link.outerHTML}</div>`;
    const plainText = qr ? `${introduction}\nDesktop: ${url}\nPhone: ${url}` : `${introduction}\nJoin: ${url}`;
    const copied = await copyFormattedInvite(html, plainText);
    if (copied) {
        reportInviteCopy(qr ? "Teams invite copied. If the QR code is missing after pasting, copy it separately." : "Teams invite copied.");
    } else {
        reportInviteCopy(qr
            ? "Couldn't copy the Teams invite. Copy the join link and QR code separately."
            : "Couldn't copy the Teams invite. Use Copy join link instead.");
    }
}

async function copyFormattedInvite(html, plainText) {
    if (navigator.clipboard?.write && typeof ClipboardItem !== "undefined") {
        try {
            const item = new ClipboardItem({
                "text/html": new Blob([html], { type: "text/html" }),
                "text/plain": new Blob([plainText], { type: "text/plain" })
            });
            await navigator.clipboard.write([item]);
            return true;
        } catch (error) {
            console.warn(error);
        }
    }

    return copyInviteAsHtml(html, plainText);
}

function copyInviteAsHtml(html, plainText) {
    // The Clipboard API is not available on plain HTTP LAN addresses.
    let wroteFormats = false;
    const writeFormats = event => {
        if (!event.clipboardData) return;
        event.clipboardData.setData("text/html", html);
        event.clipboardData.setData("text/plain", plainText);
        event.preventDefault();
        wroteFormats = true;
    };

    document.addEventListener("copy", writeFormats);
    try {
        return document.execCommand?.("copy") && wroteFormats;
    } catch (error) {
        console.warn(error);
        return false;
    } finally {
        document.removeEventListener("copy", writeFormats);
    }
}

function prepareSeat(body) {
    return fetch(connectionEndpoints.seatEndpoint, {
        method: "POST",
        headers: { "X-Fibbage-Seat": "1" },
        mode: "same-origin",
        signal: AbortSignal.timeout(10000),
        body
    });
}

async function showRecoveryCode() {
    showError("");
    try {
        const response = await prepareSeat();
        if (!response.ok) throw new Error(`Seat request failed: ${response.status}`);
        const { recoveryCode } = await response.json();
        if (!recoveryCode) {
            showError("No seat was found for this browser. Reopen the room to reconnect.");
            return;
        }
        byId("private-recovery-code").value = recoveryCode;
        show("saved-recovery-code", true);
    } catch (error) {
        console.error(error);
        showError("Couldn't load your seat recovery code. Please try again.");
    }
}

async function recoverSeat() {
    const button = byId("recover-seat-button");
    if (button.disabled) return;
    button.disabled = true;
    showError("");
    try {
        const recoveryCode = byId("recovery-code").value.trim();
        const body = new URLSearchParams({ recoveryCode });
        const response = await prepareSeat(body);
        if (response.status === 400) {
            showError("That recovery code isn't valid for this room.");
            return;
        }
        if (!response.ok) throw new Error(`Seat recovery failed: ${response.status}`);
        globalThis.location.reload();
    } catch (error) {
        console.error(error);
        showError("Couldn't recover your seat. Please try again.");
    } finally {
        button.disabled = false;
    }
}

handleForm("join-form", () => submit("Join", byId("name").value));
handleForm("recover-seat", recoverSeat);
byId("show-recovery-code").addEventListener("click", showRecoveryCode);
handleForm("start-form", () => submit("Start"));
handleForm("schedule-form", scheduleStart);
byId("round-count").addEventListener("change", changeRoundCount);
byId("cancel-start").addEventListener("click", () => submit("CancelScheduledStart"));
handleForm("bluff-form", () => submit("SubmitBluff", state.roundNumber, byId("bluff").value));
if (byId("invite-form")) handleForm("invite-form", copyInvite);
byId("invite-qr")?.addEventListener("click", copyInviteQr);
byId("invite-teams")?.addEventListener("click", copyTeamsInvite);
byId("ready").addEventListener("click", () => {
    const me = state.players.find(player => player.id === state.you);
    void submit("SetReady", !me.ready);
});
byId("reset").addEventListener("click", () => submit("Reset"));
byId("transfer-host").addEventListener("click", () => submit("TransferHost", byId("host-target").value));
byId("relinquish-host").addEventListener("click", () => submit("RelinquishHost"));
setInterval(renderTimer, 100);

connection.on("StateChanged", refresh);
connection.onreconnecting(() => connectionStatus("Connection lost. Reconnecting…"));
connection.onreconnected(() => {
    showError("");
    void refresh();
});
connection.onclose(() => {
    connectionStatus("Connection lost. Reconnecting…");
    scheduleReconnect();
});

function scheduleReconnect() {
    if (roomUnavailable || retryTimer !== undefined) return;
    retryTimer = setTimeout(() => {
        retryTimer = undefined;
        void connect();
    }, retryDelay);
    retryDelay = Math.min(retryDelay * 2, 15000);
}

function resumeConnection() {
    if (connection.state === signalR.HubConnectionState.Connected) {
        void refresh();
    } else if (connection.state === signalR.HubConnectionState.Disconnected) {
        clearTimeout(retryTimer);
        retryTimer = undefined;
        void connect();
    }
}

async function connect() {
    if (connecting || roomUnavailable || connection.state !== signalR.HubConnectionState.Disconnected) return;
    connecting = true;
    try {
        const response = await prepareSeat();
        if (response.status === 404) {
            roomUnavailable = true;
            connectionStatus("This game room no longer exists or has expired.");
            return;
        }
        if (!response.ok) throw new Error(`Seat request failed: ${response.status}`);
        await connection.start();
        retryDelay = 1000;
        await refresh();
    } catch (error) {
        console.error(error);
        connectionStatus("Couldn't connect. Retrying…");
        scheduleReconnect();
    } finally {
        connecting = false;
    }
}

document.addEventListener("visibilitychange", () => {
    if (document.visibilityState === "visible") resumeConnection();
});
globalThis.addEventListener?.("online", resumeConnection);
globalThis.addEventListener?.("pageshow", resumeConnection);
void connect();
