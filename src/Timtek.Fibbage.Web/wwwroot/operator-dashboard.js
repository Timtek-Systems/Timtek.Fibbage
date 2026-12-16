const content = document.getElementById("operator-content");
const refreshStatus = document.getElementById("operator-status");
const updatesUrl = content.dataset.updatesUrl;
const snapshotUrl = new URL(window.location.href);
snapshotUrl.search = "";
snapshotUrl.hash = "";
snapshotUrl.searchParams.set("handler", "Snapshot");
const localTime = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "medium" });
let snapshotUtc;
let receivedAt;
let countdowns = [];
let lastDisplaySignature;
let refreshInProgress = false;
let refreshRequested = false;

function updateCountdowns() {
    const now = snapshotUtc + performance.now() - receivedAt;
    for (const { element, deadline, progress } of countdowns) {
        const remaining = Math.max(0, deadline - now);
        const seconds = Math.ceil(remaining / 1000);
        const text = updatesUrl && seconds >= 60
            ? `${Math.floor(seconds / 60)}m ${String(seconds % 60).padStart(2, "0")}s`
            : `${seconds}s`;
        if (element.textContent !== text) element.textContent = text;
        if (progress) progress.value = Math.min(progress.max, remaining);
    }
}

function showSnapshot(snapshot, timestamp = Date.parse(snapshot.dataset.snapshotUtc)) {
    snapshotUtc = timestamp;
    receivedAt = performance.now();
    for (const element of snapshot.querySelectorAll("[data-local-time]")) {
        element.textContent = localTime.format(new Date(element.dateTime));
    }
    countdowns = Array.from(snapshot.querySelectorAll("[data-countdown]"), element => ({
        element,
        deadline: Date.parse(element.dateTime),
        progress: element.closest("[data-display-timer]")?.querySelector("progress")
    }));
    updateCountdowns();
    refreshStatus.textContent = `Last updated: ${localTime.format(snapshotUtc)}`;
}

function displaySignature(snapshot) {
    const copy = snapshot.cloneNode(true);
    for (const timer of copy.querySelectorAll("[data-countdown]")) timer.textContent = "";
    for (const progress of copy.querySelectorAll("progress")) progress.removeAttribute("value");
    return copy.innerHTML;
}

function renderDisplay(snapshot) {
    const signature = displaySignature(snapshot);
    if (signature !== lastDisplaySignature) {
        const previous = content.firstElementChild;
        const phaseChanged = ["displayPhase", "displayRound"].some(key => previous?.dataset[key] !== snapshot.dataset[key]);
        const standings = snapshot.querySelector("[data-display-standings]");
        const acceptingInput = ["Writing", "Voting"].includes(snapshot.dataset.displayPhase);
        const standingsChanged = (phaseChanged || !acceptingInput)
            && standings?.innerHTML !== previous?.querySelector("[data-display-standings]")?.innerHTML;
        snapshot.toggleAttribute("data-animate-phase", phaseChanged);
        snapshot.toggleAttribute("data-animate-standings", standingsChanged);
        content.replaceChildren(snapshot);
        lastDisplaySignature = signature;
    }
    showSnapshot(content.firstElementChild, Date.parse(snapshot.dataset.snapshotUtc));
}

async function refresh() {
    try {
        const response = await fetch(snapshotUrl, {
            cache: "no-store", redirect: "error", signal: AbortSignal.timeout(10000)
        });
        if ([401, 403, 404].includes(response.status)) {
            content.replaceChildren();
            countdowns = [];
            snapshotUtc = undefined;
            lastDisplaySignature = undefined;
            refreshStatus.textContent = "Room or operator access no longer available.";
            return;
        }
        if (!response.ok) {
            throw new Error(`Refresh returned HTTP ${response.status}`);
        }

        const html = await response.text();
        const fragment = new DOMParser().parseFromString(html, "text/html");
        const snapshot = fragment.body.firstElementChild;
        if (!Number.isFinite(Date.parse(snapshot?.dataset.snapshotUtc))) {
            throw new Error("Missing snapshot timestamp");
        }

        if (updatesUrl) {
            renderDisplay(snapshot);
            return;
        }
        const active = document.activeElement;
        const link = content.contains(active) && active instanceof HTMLAnchorElement ? active.href : null;
        const oldTable = content.querySelector(".operator-table");
        content.replaceChildren(snapshot);
        const newTable = content.querySelector(".operator-table");
        if (oldTable && newTable) {
            newTable.scrollLeft = oldTable.scrollLeft;
        }
        if (link) {
            const replacement = Array.from(content.querySelectorAll("a")).find(anchor => anchor.href === link);
            (replacement ?? newTable)?.focus({ preventScroll: true });
        } else if (active === oldTable) {
            newTable?.focus({ preventScroll: true });
        }
        showSnapshot(snapshot);
    } catch (error) {
        const lastUpdated = snapshotUtc === undefined ? "" : ` Last updated: ${localTime.format(snapshotUtc)}.`;
        refreshStatus.textContent = `Could not refresh. Retrying.${lastUpdated}`;
        console.warn("Could not refresh the operator dashboard.", error);
    }
}

async function requestRefresh() {
    refreshRequested = true;
    if (refreshInProgress) return;
    refreshInProgress = true;
    try {
        while (refreshRequested) {
            refreshRequested = false;
            await refresh();
        }
    } finally {
        refreshInProgress = false;
    }
}

function subscribeToUpdates() {
    const connection = new signalR.HubConnectionBuilder().withUrl(updatesUrl).withAutomaticReconnect().build();
    connection.on("StateChanged", requestRefresh);
    connection.onreconnected(requestRefresh);

    async function connect() {
        if (connection.state !== signalR.HubConnectionState.Disconnected) return;
        try {
            await connection.start();
            await requestRefresh();
        } catch (error) {
            console.warn("Live display updates are unavailable; using periodic refresh.", error);
        }
    }

    window.setInterval(connect, 5000);
    void connect();
}

const initialSnapshot = content.firstElementChild;
if (updatesUrl) lastDisplaySignature = displaySignature(initialSnapshot);
showSnapshot(initialSnapshot);
window.setInterval(updateCountdowns, updatesUrl ? 100 : 250);
window.setInterval(requestRefresh, 5000);
if (updatesUrl && window.signalR) subscribeToUpdates();
