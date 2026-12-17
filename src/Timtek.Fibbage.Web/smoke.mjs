import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { mkdtemp, readFile, rm } from "node:fs/promises";
import { get as httpGet } from "node:http";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { test } from "node:test";
import { runInNewContext } from "node:vm";
import { HubConnectionBuilder } from "@microsoft/signalr";

test("a sleeping tab reconnects on wake even after SignalR stops retrying", async () => {
    const script = await readFile(new URL("./wwwroot/game.js", import.meta.url), "utf8");
    const elements = new Map();
    const events = new Map();
    const retries = new Map();
    let starts = 0;
    let reads = 0;
    const byId = id => {
        if (!elements.has(id)) elements.set(id, { dataset: {}, addEventListener() {}, replaceChildren() {} });
        return elements.get(id);
    };
    byId("connection").dataset.seatEndpoint = "/rooms/test/seat";
    const view = {
        phase: "Lobby", you: "player", host: "player", players: [{ id: "player", name: "Host" }],
        questionPacks: [], answers: [], choices: []
    };
    let closed;
    const connection = {
        state: "Disconnected",
        on() {}, onreconnecting() {}, onreconnected() {},
        onclose(callback) { closed = callback; },
        async start() { starts++; this.state = "Connected"; },
        async invoke(method) { assert.equal(method, "GetState"); reads++; return view; }
    };
    class HubConnectionBuilder {
        withUrl() { return this; }
        withAutomaticReconnect() { return this; }
        build() { return connection; }
    }
    const document = {
        getElementById: byId, createElement: () => ({}), visibilityState: "visible",
        addEventListener: (event, listener) => events.set(event, listener)
    };
    runInNewContext(script, {
        document, signalR: { HubConnectionBuilder, HubConnectionState: { Connected: "Connected", Disconnected: "Disconnected" } },
        fetch: async () => new Response("{}"), AbortSignal, console, setInterval() {},
        setTimeout(callback, delay) { retries.set(callback, delay); return callback; },
        clearTimeout: callback => retries.delete(callback)
    });
    await new Promise(setImmediate);
    assert.equal(reads, 1);

    document.visibilityState = "hidden";
    connection.state = "Disconnected";
    closed();
    assert.equal(retries.size, 1);
    document.visibilityState = "visible";
    events.get("visibilitychange")();
    await new Promise(setImmediate);
    assert.equal(retries.size, 0);
    assert.equal(starts, 2);
    assert.equal(reads, 2);
    assert.equal(byId("start-form").hidden, false);
});

const url = "http://192.168.10.25:5080/";
const src = "data:image/png;base64,iVBORw0KGgo=";
const imageHtml = `<img src="${src}" alt="Join the game">`;

async function clickInviteControl(buttonId, clipboard, { includeQrCode = true } = {}) {
    const script = await readFile(new URL("./wwwroot/game.js", import.meta.url), "utf8");
    const listeners = new Map();
    const elements = new Map();
    const formats = new Map();
    function byId(id) {
        if (!elements.has(id)) {
            elements.set(id, {
                dataset: {},
                addEventListener: (type, listener) => listeners.set(`${id}:${type}`, listener)
            });
        }
        return elements.get(id);
    }
    byId("invite-url").value = url;
    Object.assign(byId("invite-qr-image"), { src, outerHTML: imageHtml });
    const document = {
        getElementById: id => !includeQrCode && (id === "invite-qr" || id === "invite-qr-image") ? null : byId(id),
        createElement(tag) {
            assert.equal(tag, "a");
            return { get outerHTML() { return `<a href="${this.href}">${this.textContent}</a>`; } };
        },
        addEventListener: (type, listener) => listeners.set(type, listener),
        removeEventListener: type => listeners.delete(type),
        execCommand: command => {
            assert.equal(command, "copy");
            let prevented = false;
            listeners.get("copy")?.({
                clipboardData: { setData: (type, value) => formats.set(type, value) },
                preventDefault: () => { prevented = true; }
            });
            return prevented;
        }
    };
    const connection = { on() {}, onreconnecting() {}, onreconnected() {}, onclose() {}, start: () => new Promise(() => {}) };
    class HubConnectionBuilder {
        withUrl() { return this; }
        withAutomaticReconnect() { return this; }
        build() { return connection; }
    }
    class ClipboardItem {
        constructor(data) { this.data = data; }
    }
    runInNewContext(script, {
        document, navigator: { clipboard }, signalR: { HubConnectionBuilder, HubConnectionState: { Disconnected: "Disconnected" } },
        ClipboardItem, Blob, fetch, setInterval() {}
    });
    const click = listeners.get(`${buttonId}:click`);
    assert.ok(click, `${buttonId} should have a click handler`);
    await click();
    return { formats, status: byId("invite-status").textContent };
}

test("clicking the lobby QR copies its PNG or rich HTML with a link fallback", async t => {
    const clickQr = clipboard => clickInviteControl("invite-qr", clipboard);

    await t.test("uses image/png when the browser supports image clipboard writes", async () => {
        let copied;
        const result = await clickQr({
            write: async ([item]) => { copied = await item.data["image/png"]; }
        });
        assert.equal(copied.type, "image/png");
        assert.deepEqual(Buffer.from(await copied.arrayBuffer()), Buffer.from("iVBORw0KGgo=", "base64"));
        assert.equal(result.status, "QR code copied.");
    });

    await t.test("copies the embedded QR and plain link over HTTP", async () => {
        const { formats } = await clickQr(undefined);
        assert.equal(formats.get("text/html"), imageHtml);
        assert.equal(formats.get("text/plain"), url);
    });
});

test("Copy for Teams copies the full invite in rich HTML and plain text", async t => {
    const introduction = "Play Fibbage - the network bluffing game. Works in any web browser.";
    function assertInvite(formats) {
        const html = formats.get("text/html");
        assert.ok(html.includes(introduction));
        assert.ok(html.includes(`Desktop: <a href="${url}">${url}</a>`));
        assert.ok(html.includes(`Phone: ${imageHtml}`));
        assert.equal(formats.get("text/plain"), `${introduction}\nDesktop: ${url}\nPhone: ${url}`);
    }

    await t.test("writes one clipboard item with both formats", async () => {
        const formats = new Map();
        await clickInviteControl("invite-teams", {
            write: async items => {
                assert.equal(items.length, 1);
                for (const [type, blob] of Object.entries(items[0].data)) {
                    formats.set(type, await blob.text());
                }
            }
        });
        assertInvite(formats);
    });

    await t.test("copies both formats on plain HTTP", async () => {
        const { formats } = await clickInviteControl("invite-teams", undefined);
        assertInvite(formats);
    });
});

test("Copy for Teams copies a link-only invite when the lobby QR code is hidden", async () => {
    let result;
    await assert.doesNotReject(async () => {
        result = await clickInviteControl("invite-teams", undefined, { includeQrCode: false });
    });
    const introduction = "Play Fibbage - the network bluffing game. Works in any web browser.";
    assert.equal(result.formats.get("text/html"), `<div>${introduction}</div><div>Join: <a href="${url}">${url}</a></div>`);
    assert.equal(result.formats.get("text/plain"), `${introduction}\nJoin: ${url}`);
    assert.equal(result.status, "Teams invite copied.");
});

test("the browser displays planned rounds and packs and counts down to the scheduled start", async () => {
    const script = await readFile(new URL("./wwwroot/game.js", import.meta.url), "utf8");
    const elements = new Map();
    const listeners = new Map();
    const byId = id => {
        if (!elements.has(id)) {
            elements.set(id, {
                dataset: {},
                children: [],
                addEventListener: (type, listener) => listeners.set(`${id}:${type}`, listener),
                append(...children) { this.children.push(...children); },
                replaceChildren() {}
            });
        }
        return elements.get(id);
    };
    let serverView;
    let finishFirstSave;
    const roundChanges = [];
    const connection = {
        state: "Connected",
        on() {}, onreconnecting() {}, onreconnected() {}, onclose() {},
        start: () => new Promise(() => {}),
        async invoke(method, value, enabled) {
            if (method === "GetState") return serverView;
            if (method === "SetPackEnabled") {
                assert.equal(byId("question-packs").disabled, true);
                assert.equal(byId("start").disabled, true);
                const questionPacks = serverView.questionPacks.map(pack =>
                    pack.id === value ? { ...pack, enabled } : pack);
                if (!questionPacks.some(pack => pack.enabled)) return "Keep at least one question pack enabled.";
                serverView = { ...serverView, questionPacks };
                return null;
            }
            assert.equal(method, "SetRounds");
            assert.equal(byId("round-count").disabled, false);
            assert.equal(byId("start").disabled, true);
            roundChanges.push(value);
            if (roundChanges.length === 1) {
                await new Promise(resolve => { finishFirstSave = resolve; });
            }
            serverView = { ...serverView, totalRounds: value };
            return null;
        }
    };
    class HubConnectionBuilder {
        withUrl() { return this; }
        withAutomaticReconnect() { return this; }
        build() { return connection; }
    }
    let elapsed = 5000;
    const { render, renderTimer } = runInNewContext(`${script}\n({ render, renderTimer })`, {
        document: {
            getElementById: byId,
            addEventListener() {},
            createElement: () => ({
                children: [],
                append(...children) { this.children.push(...children); },
                addEventListener(type, listener) { this[type] = listener; }
            })
        },
        signalR: { HubConnectionBuilder, HubConnectionState: { Connected: "Connected", Disconnected: "Disconnected" } },
        performance: { now: () => elapsed },
        console,
        setInterval() {}
    });
    const lobby = {
        phase: "Lobby", players: [{ id: "guest", name: "Grace" }], you: "guest", host: "host", playersNeededToStart: 1,
        serverUtc: "2026-12-03T11:57:30Z", roundNumber: 0, totalRounds: 5, answers: [], choices: [],
        questionPacks: [
            { id: "general", name: "General Trivia", enabled: true },
            { id: "dune", name: "Dune", enabled: false }
        ]
    };
    render(lobby);
    assert.equal(byId("ready").textContent, "Mark ready");
    assert.equal(byId("ready").dataset.urgent, "false");
    assert.equal(byId("lobby-round-count").textContent, "Planned game: 5 rounds");
    assert.equal(byId("start-form").hidden, true);
    assert.equal(byId("question-packs").hidden, true);
    assert.equal(byId("lobby-pack-summary").textContent, "Enabled packs: General Trivia");

    const schedule = { startsAtUtc: "2026-12-03T12:00:00Z" };
    serverView = { ...lobby, scheduledStart: schedule, host: "guest", playersNeededToStart: 0, totalRounds: 10 };
    render(serverView);
    assert.equal(byId("round-count").value, "10");
    assert.equal(byId("scheduled-start").hidden, false);
    assert.equal(byId("lobby-timer").textContent, "2m 30s");
    assert.equal(byId("question-packs").hidden, false);
    const [general, dune] = byId("pack-options").children.map(label => label.children[0]);
    general.checked = false;
    await general.change();
    assert.equal(general.checked, true);
    assert.match(byId("error").textContent, /at least one question pack/);
    dune.checked = true;
    await dune.change();
    general.checked = false;
    await general.change();
    assert.equal(byId("lobby-pack-summary").textContent, "Enabled packs: Dune");
    const changeRounds = listeners.get("round-count:change");
    byId("round-count").value = "5";
    const saving = changeRounds();
    byId("round-count").value = "1";
    await changeRounds();
    assert.deepEqual(roundChanges, [5]);
    finishFirstSave();
    await saving;
    assert.deepEqual(roundChanges, [5, 1]);
    assert.equal(byId("round-count").value, "1");
    assert.equal(byId("lobby-round-count").textContent, "Planned game: 1 round");
    assert.equal(byId("lobby-timer").textContent, "2m 30s");
    assert.equal(byId("start").disabled, false);

    render({ ...serverView, host: "host" });
    assert.equal(byId("lobby-round-count").textContent, "Planned game: 1 round");
    assert.equal(byId("start-form").hidden, true);
    assert.equal(byId("question-packs").hidden, true);
    assert.equal(byId("lobby-pack-summary").textContent, "Enabled packs: Dune");

    elapsed += 89_000;
    renderTimer();
    assert.equal(byId("lobby-timer").textContent, "1m 01s");
    assert.equal(byId("ready").dataset.urgent, "false");
    elapsed += 1000;
    renderTimer();
    assert.equal(byId("lobby-timer").textContent, "1m 00s");
    assert.equal(byId("ready").dataset.urgent, "true");
    assert.match(byId("ready").textContent, /starts soon/);

    const finalMinuteLobby = { ...serverView, serverUtc: "2026-12-03T11:59:00Z" };
    render({ ...finalMinuteLobby, players: [{ ...lobby.players[0], ready: true }] });
    assert.equal(byId("ready").textContent, "Mark not ready");
    assert.equal(byId("ready").dataset.urgent, "false");
    render(finalMinuteLobby);
    assert.equal(byId("ready").dataset.urgent, "true");
    render({ ...finalMinuteLobby, scheduledStart: null });
    assert.equal(byId("ready").textContent, "Mark ready");
    assert.equal(byId("ready").dataset.urgent, "false");
    render(finalMinuteLobby);
    elapsed += 60_000;
    renderTimer();
    assert.equal(byId("lobby-timer").textContent, "0s");
    assert.equal(byId("ready").dataset.urgent, "false");

    render({ ...lobby, scheduledStartMissed: true });
    assert.equal(byId("scheduled-start").hidden, true);
    assert.match(byId("lobby-message").textContent, /didn.t start.*three connected players/i);
});

test("the player countdown bar drains from the server start time and resets for the next action", async () => {
    const script = await readFile(new URL("./wwwroot/game.js", import.meta.url), "utf8");
    const elements = new Map();
    const byId = id => {
        if (!elements.has(id)) {
            elements.set(id, { dataset: {}, hidden: true, addEventListener() {}, replaceChildren() {} });
        }
        return elements.get(id);
    };
    const connection = { on() {}, onreconnecting() {}, onreconnected() {}, onclose() {}, start: () => new Promise(() => {}) };
    class HubConnectionBuilder {
        withUrl() { return this; }
        withAutomaticReconnect() { return this; }
        build() { return connection; }
    }
    let elapsed = 0;
    const { render, renderTimer } = runInNewContext(`${script}\n({ render, renderTimer })`, {
        document: { getElementById: byId, addEventListener() {} },
        signalR: { HubConnectionBuilder, HubConnectionState: { Disconnected: "Disconnected" } },
        performance: { now: () => elapsed },
        setInterval() {}
    });
    const view = { players: [], answers: [], choices: [], questionPacks: [], roundNumber: 1, totalRounds: 1 };
    const writing = {
        ...view, phase: "Writing", countdownStartedUtc: "2026-12-16T12:00:00Z",
        serverUtc: "2026-12-16T12:00:00Z", deadlineUtc: "2026-12-16T12:00:30Z"
    };
    const gauge = byId("round-progress");
    const lobbyGauge = byId("lobby-progress");
    render(writing);
    assert.equal(gauge.hidden, false);
    assert.equal(gauge.max, 30000);
    assert.equal(gauge.value, 30000);
    elapsed += 10000;
    renderTimer();
    assert.equal(gauge.value, 20000);
    render({ ...writing, submitted: true, serverUtc: "2026-12-16T12:00:10Z" });
    assert.equal(gauge.value, 20000);
    assert.equal(byId("timer").textContent, "20s");
    render({
        ...view, phase: "Voting", countdownStartedUtc: "2026-12-16T12:00:10Z",
        serverUtc: "2026-12-16T12:00:15Z", deadlineUtc: "2026-12-16T12:00:30Z"
    });
    assert.equal(gauge.max, 20000);
    assert.equal(gauge.value, 15000);
    elapsed += 20000;
    renderTimer();
    assert.equal(gauge.value, 0);
    render({ ...view, phase: "Finished" });
    assert.equal(gauge.hidden, true);
    const lobby = { ...view, phase: "Lobby", serverUtc: "2026-12-16T11:59:00Z" };
    render({
        ...lobby, countdownStartedUtc: "2026-12-16T11:58:00Z",
        scheduledStart: { startsAtUtc: "2026-12-16T12:00:00Z" }
    });
    assert.equal(lobbyGauge.hidden, false);
    assert.equal(lobbyGauge.max, 120000);
    assert.equal(lobbyGauge.value, 60000);
    elapsed += 30000;
    renderTimer();
    assert.equal(lobbyGauge.value, 30000);
    render(lobby);
    assert.equal(lobbyGauge.hidden, true);
});

test("the browser shows round input progress and reveals shared bluff authors with signed points", async () => {
    const script = await readFile(new URL("./wwwroot/game.js", import.meta.url), "utf8");
    const elements = new Map();
    const createElement = () => ({
        dataset: {}, children: [], addEventListener() {},
        append(...children) { this.children.push(...children); },
        replaceChildren(...children) { this.children = children; },
        setAttribute(name, value) { this[name] = value; }
    });
    const byId = id => {
        if (!elements.has(id)) elements.set(id, createElement());
        return elements.get(id);
    };
    const connection = { on() {}, onreconnecting() {}, onreconnected() {}, onclose() {}, start: () => new Promise(() => {}) };
    class HubConnectionBuilder {
        withUrl() { return this; }
        withAutomaticReconnect() { return this; }
        build() { return connection; }
    }
    const { renderAnswers, renderStandings } = runInNewContext(`${script}\n({ renderAnswers, renderStandings })`, {
        document: { getElementById: byId, createElement, addEventListener() {} },
        signalR: { HubConnectionBuilder, HubConnectionState: { Disconnected: "Disconnected" } },
        setInterval() {}
    });
    const players = [
        { id: "a", name: "Ada", inputComplete: true, score: 0 },
        { id: "b", name: "Grace", inputComplete: false, score: 0 }
    ];
    renderStandings({ phase: "Writing", players }, false);
    const [submitted, waiting] = byId("players").children;
    assert.equal(submitted.children[0]["aria-label"], "Bluff submitted");
    assert.equal(waiting.children.length, 0);
    renderStandings({ phase: "Voting", players }, false);
    assert.equal(byId("players").children[0].children[0]["aria-label"], "Vote recorded");

    const reveal = {
        phase: "Reveal", roundNumber: 1, correctAnswerId: "truth",
        players: [players[0], { ...players[1], score: -500, roundPoints: -500 }],
        answers: [
            { id: "truth", text: "Jupiter", authorIds: [] },
            { id: "bluff", text: "Venus", authorIds: ["a", "b"] }
        ]
    };
    renderStandings(reveal, false);
    assert.ok(byId("players").children.every(entry => entry.children.length === 0));
    assert.match(byId("players").children[1].textContent, /\(-500\)$/);
    renderAnswers(reveal);
    const [truth, bluff] = byId("answers").children;
    assert.equal(truth.className, "truth");
    assert.equal(truth.textContent, "Truth: Jupiter");
    assert.equal(bluff.className, "bluff");
    assert.equal(bluff.textContent, "Bluff: Venus — by Ada, Grace");
});

test("the browser identifies an acting host and only shows host controls to that host", async () => {
    const script = await readFile(new URL("./wwwroot/game.js", import.meta.url), "utf8");
    const elements = new Map();
    const byId = id => {
        if (!elements.has(id)) {
            const element = {
                id, hidden: false, value: "", dataset: {}, children: [],
                addEventListener() {},
                append(...children) { this.children.push(...children); },
                replaceChildren(...children) { this.children = children; }
            };
            if (id === "host-target") {
                Object.defineProperty(element, "options", { get() { return this.children; } });
            }
            elements.set(id, element);
        }
        return elements.get(id);
    };
    class HubConnectionBuilder {
        withUrl() { return this; }
        withAutomaticReconnect() { return this; }
        build() {
            return {
                on() {}, onreconnecting() {}, onreconnected() {}, onclose() {},
                start: () => new Promise(() => {})
            };
        }
    }
    const renderHostControls = runInNewContext(`${script}\nrenderHostControls`, {
        document: { getElementById: byId, createElement: () => ({}), addEventListener() {} },
        signalR: { HubConnectionBuilder, HubConnectionState: { Disconnected: "Disconnected" } },
        setInterval() {}
    });
    const view = {
        you: "acting", host: "acting", hostOwnerId: "owner",
        hostGraceDeadlineUtc: null, serverUtc: "2026-12-09T12:00:00Z",
        players: [
            { id: "owner", name: "Ada", online: false },
            { id: "acting", name: "Grace", online: true },
            { id: "guest", name: "Katherine", online: true }
        ]
    };
    const me = view.players[1];
    renderHostControls(view, me, true);
    assert.equal(byId("host-controls").hidden, false);
    assert.match(byId("host-status").textContent, /Grace is acting host/);
    assert.deepEqual(byId("host-target").children.map(option => option.value), ["guest"]);

    renderHostControls({ ...view, you: "guest" }, view.players[2], false);
    assert.equal(byId("host-controls").hidden, true);
    assert.equal(byId("host-status").hidden, false);
});

test("pack checkboxes display the name and question count, even for a disabled pack", async () => {
    const script = await readFile(new URL("./wwwroot/game.js", import.meta.url), "utf8");
    const labels = [];
    const element = { dataset: {}, addEventListener() {}, append: label => labels.push(label.children[1]) };
    const connection = { on() {}, onreconnecting() {}, onreconnected() {}, onclose() {}, start: () => new Promise(() => {}) };
    class HubConnectionBuilder {
        withUrl() { return this; }
        withAutomaticReconnect() { return this; }
        build() { return connection; }
    }
    const renderPackOptions = runInNewContext(`${script}\nrenderPackOptions`, {
        document: {
            getElementById: () => element,
            addEventListener() {},
            createElement: () => ({ addEventListener() {}, append(...children) { this.children = children; } })
        },
        signalR: { HubConnectionBuilder, HubConnectionState: { Disconnected: "Disconnected" } },
        setInterval() {}
    });
    const packs = [
        { id: "general", name: "General Trivia", enabled: true },
        { id: "dune", name: "Dune", enabled: false }
    ];
    const counts = { general: 200, dune: 100 };
    renderPackOptions(packs, counts);
    assert.deepEqual(labels, ["General Trivia (200)", "Dune (100)"]);
});

async function startApp(t, config = {}) {
    const dll = join("bin", "Debug", "net11.0", "Timtek.Fibbage.Web.dll");
    const temporaryHistory = config.QuestionHistory__Directory ? null : await mkdtemp(join(tmpdir(), "fibbage-smoke-"));
    const env = { ...process.env, QuestionHistory__Directory: temporaryHistory, ...config };
    const app = spawn("dotnet", [dll, "--urls", "http://127.0.0.1:0"], { env });
    t.after(async () => {
        if (app.exitCode === null && app.signalCode === null) {
            const exited = once(app, "exit");
            app.kill();
            await exited;
        }
        if (temporaryHistory) await rm(temporaryHistory, { recursive: true, force: true });
    });

    return await new Promise((resolve, reject) => {
        let output = "";
        app.on("error", reject);
        app.on("exit", code => reject(new Error(`Web host exited (${code}):\n${output}`)));
        app.stderr.on("data", data => { output += data; });
        app.stdout.on("data", data => {
            output += data;
            const address = output.match(/Now listening on: (http:\/\/127\.0\.0\.1:\d+)/)?.[1];
            if (address) resolve(address);
        });
    });
}

test("the metrics dashboard groups each live reading with its history", async t => {
    const key = "a".repeat(64);
    const url = await startApp(t, { OperatorDashboard__ProxyKey: key });
    const response = await fetch(`${url}/admin/metrics`, { headers: { "X-Fibbage-Operator-Key": key } });
    assert.equal(response.status, 200);
    const html = await response.text();
    const panels = html.match(/<section\b[^>]*>[\s\S]*?<\/section>/g) ?? [];
    for (const [reading, chart] of [
        ["rooms-total", "rooms-chart"],
        ["players-total", "players-chart"],
        ["connections-total", "connections-chart"],
        ["cpu-current", "cpu-chart"],
        ["working-set-current", "memory-chart"]
    ]) {
        assert.ok(panels.some(panel => panel.includes(`id="${reading}"`) && panel.includes(`id="${chart}"`)),
            `${reading} and ${chart} should be in the same panel`);
    }
});

test("the local operator preview needs an explicit Development opt-in and a loopback host", async t => {
    const previewConfig = {
        ASPNETCORE_ENVIRONMENT: "Development",
        DOTNET_ENVIRONMENT: "Development",
        OperatorDashboard__LocalPreview: "true",
        OperatorDashboard__ProxyKey: ""
    };
    const preview = await startApp(t, previewConfig);
    const dashboards = ["/admin/metrics", "/admin/metrics?handler=Snapshot", "/admin/games", "/admin/games?handler=Snapshot"];
    for (const path of dashboards) {
        const response = await fetch(preview + path);
        assert.equal(response.status, 200, path);
    }

    const externalHostStatus = await new Promise((resolve, reject) => {
        httpGet(`${preview}/admin/metrics`, { headers: { Host: "example.invalid" } }, response => {
            response.resume();
            resolve(response.statusCode);
        }).on("error", reject);
    });
    assert.equal(externalHostStatus, 404);

    for (const override of [
        { ASPNETCORE_ENVIRONMENT: "Production", DOTNET_ENVIRONMENT: "Production" },
        { OperatorDashboard__LocalPreview: "false" },
        { OperatorDashboard__ProxyKey: "a".repeat(64) }
    ]) {
        const url = await startApp(t, { ...previewConfig, ...override });
        const response = await fetch(`${url}/admin/metrics?handler=Snapshot`);
        assert.equal(response.status, 404);
    }
});

async function renderMetrics(snapshot) {
    const script = await readFile(new URL("./wwwroot/operator-metrics.js", import.meta.url), "utf8");
    const elements = new Map();
    function makeElement(tag) {
        return {
            tag, children: [], attributes: {}, dataset: { metricLabel: "Metric trend" },
            append(...children) { this.children.push(...children); },
            replaceChildren(...children) { this.children = children; },
            setAttribute(name, value) { this.attributes[name] = value; }
        };
    }
    function byId(id) {
        if (!elements.has(id)) elements.set(id, makeElement(id));
        return elements.get(id);
    }
    await new Promise(resolve => {
        runInNewContext(script, {
            document: {
                getElementById: byId,
                createElement: makeElement,
                createElementNS: (_, tag) => makeElement(tag)
            },
            window: { location: { origin: "http://127.0.0.1" }, setTimeout: resolve },
            URL, AbortSignal, console,
            fetch: async () => new Response(JSON.stringify(snapshot))
        });
    });
    assert.match(byId("metrics-status").textContent, /Last sample:/);
    return byId;
}

test("the metrics dashboard fills its capacity bars and phase breakdown from the live sample", async () => {
    const current = {
        sampledAtUtc: "2026-12-08T17:00:00Z", activeRooms: 3, onlinePlayers: 12, signalRConnections: 15,
        cpuPercentage: 7.5, workingSetBytes: 64 * 1024 * 1024,
        roomsByPhase: [{ phase: "Lobby", count: 3 }, { phase: "Writing", count: 0 }]
    };
    const byId = await renderMetrics({ current, history: [current], maximumRooms: 10, maximumConnections: 30, uptimeSeconds: 3900 });
    assert.equal(byId("rooms-meter").value, 3);
    assert.equal(byId("rooms-meter").max, 10);
    assert.equal(byId("connections-meter").value, 15);
    assert.equal(byId("connections-meter").max, 30);
    assert.equal(byId("cpu-current").textContent, "7.5%");
    assert.equal(byId("process-uptime").textContent, "1h 5m");
    const phaseRows = byId("phase-breakdown").children;
    assert.deepEqual(phaseRows.map(row => row.children.map(child => child.textContent ?? child.value)),
        [["Lobby", 3, "3"], ["Writing", 0, "0"]]);
});

test("the metrics dashboard identifies CPU usage as unavailable until a second sample", async () => {
    const current = {
        sampledAtUtc: "2026-12-08T17:00:00Z", activeRooms: 0, onlinePlayers: 0, signalRConnections: 0,
        cpuPercentage: null, workingSetBytes: 64 * 1024 * 1024, roomsByPhase: []
    };
    const byId = await renderMetrics({ current, history: [current], maximumRooms: 10, maximumConnections: 30, uptimeSeconds: 0 });
    assert.equal(byId("cpu-current").textContent, "\u2014");
    assert.ok(byId("cpu-chart").children.some(child => child.textContent === "Waiting for samples"));
    assert.equal(byId("cpu-caption").textContent, "Waiting for a second sample");
});

async function createRoom(url) {
    const landing = await fetch(url);
    assert.equal(landing.status, 200);
    const html = await landing.text();
    assert.match(html, /Create game/);
    const token = html.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1];
    const cookie = landing.headers.getSetCookie().map(value => value.split(";")[0]).join("; ");
    assert.ok(token && cookie, "the create form has an antiforgery token and cookie");
    const created = await fetch(`${url}/`, {
        method: "POST", redirect: "manual", headers: { Cookie: cookie },
        body: new URLSearchParams({ __RequestVerificationToken: token })
    });
    assert.equal(created.status, 302);
    const path = created.headers.get("location");
    assert.match(path, /^\/rooms\/[0-9a-f]{32}$/);
    return path;
}

async function openRoom(url, path, cookie) {
    const headers = cookie ? { Cookie: cookie } : {};
    const page = await fetch(`${url}${path}`, { headers });
    assert.equal(page.status, 200);
    const html = await page.text();
    assert.match(html, /Timtek Systems/);
    assert.doesNotMatch(html, /id="invite-qr"/);
    assert.ok(html.includes(`data-game-endpoint="${path}/game"`));
    assert.ok(html.includes(`data-seat-endpoint="${path}/seat"`));
    const prepared = await prepareSeat(url, path, cookie);
    assert.equal(prepared.status, 200);
    await prepared.arrayBuffer();
    cookie ??= prepared.headers.getSetCookie().find(value => value.startsWith("fibbage-seat=")).split(";")[0];
    const client = new HubConnectionBuilder()
        .withUrl(`${url}${path}/game`, { headers: { Cookie: cookie } })
        .build();
    await client.start();
    return { client, cookie, html };
}

test("a cross-site invite navigation does not replace a seat cookie omitted by the browser", async t => {
    const url = await startApp(t);
    const path = await createRoom(url);
    const page = await fetch(url + path, { headers: { "Sec-Fetch-Site": "cross-site" } });
    assert.equal(page.status, 200);
    assert.equal(page.headers.getSetCookie().some(cookie => cookie.startsWith("fibbage-seat=")), false);
});

test("the original host regains a scheduled lobby after their browser resumes", { timeout: 90_000 }, async t => {
    const url = await startApp(t);
    const path = await createRoom(url);
    const host = await openRoom(url, path);
    t.after(() => host.client.stop());
    assert.equal(await host.client.invoke("Join", "Original host"), null);
    const initial = await host.client.invoke("GetState");
    const startsAt = new Date(Date.now() + 300_000).toISOString();
    assert.equal(await host.client.invoke("ScheduleStart", startsAt), null);
    const guest = await openRoom(url, path);
    t.after(() => guest.client.stop());
    assert.equal(await guest.client.invoke("Join", "Guest"), null);
    await host.client.stop();
    await waitForState(guest, view => view.host === view.you, "guest taking temporary host control", { timeout: 75_000 });
    await host.client.start();
    const resumed = await host.client.invoke("GetState");
    assert.equal(resumed.host, initial.you);
    assert.equal(resumed.you, initial.you);
    assert.equal(resumed.players.length, 2);
    assert.equal(Date.parse(resumed.scheduledStart.startsAtUtc), Date.parse(startsAt));
    assert.equal(await host.client.invoke("CancelScheduledStart"), null);
});

test("a lost browser cookie can be recovered with a private room code, not a display name", async t => {
    const url = await startApp(t);
    const path = await createRoom(url);
    const otherPath = await createRoom(url);
    const host = await openRoom(url, path);
    t.after(() => host.client.stop());
    assert.equal(await host.client.invoke("Join", "Original host"), null);
    const initial = await host.client.invoke("GetState");

    const prepared = await prepareSeat(url, path, host.cookie);
    assert.equal(prepared.status, 200);
    const { recoveryCode } = await prepared.json();
    assert.match(recoveryCode, /^[0-9a-f]{32}$/);
    assert.match(prepared.headers.get("cache-control"), /no-store/);
    const renewed = prepared.headers.getSetCookie().find(cookie => cookie.startsWith(`${host.cookie};`));
    assert.match(renewed, /samesite=lax/i);
    assert.match(renewed, /httponly/i);

    const publicInvite = await fetch(url + path);
    assert.ok(!(await publicInvite.text()).includes(recoveryCode));
    const guest = await openRoom(url, path);
    t.after(() => guest.client.stop());
    assert.match(await guest.client.invoke("Join", "Original host"), /already in use/i);
    assert.equal((await prepareSeat(url, otherPath, guest.cookie, recoveryCode)).status, 400);
    assert.equal((await prepareSeat(url, path, guest.cookie, "Original host")).status, 400);
    const untrusted = await fetch(`${url}${path}/seat`, { method: "POST" });
    assert.equal(untrusted.status, 400);

    await host.client.stop();
    const recovery = await prepareSeat(url, path, guest.cookie, recoveryCode);
    assert.equal(recovery.status, 204);
    const recoveryCookie = recovery.headers.getSetCookie().find(cookie => cookie.startsWith("fibbage-seat-recovery="));
    assert.ok(recoveryCookie);
    assert.match(recoveryCookie, new RegExp(`path=${path};`, "i"));
    const recovered = await openRoom(url, path, `${guest.cookie}; ${recoveryCookie.split(";")[0]}`);
    t.after(() => recovered.client.stop());
    const view = await recovered.client.invoke("GetState");
    assert.equal(view.you, initial.you);
    assert.equal(view.host, initial.you);
    assert.equal(view.players.length, 1);
    assert.equal((await guest.client.invoke("GetState")).you, null);
});

function prepareSeat(url, path, cookie, recoveryCode) {
    const headers = { "X-Fibbage-Seat": "1" };
    if (cookie) headers.Cookie = cookie;
    const body = recoveryCode === undefined ? undefined : new URLSearchParams({ recoveryCode });
    return fetch(`${url}${path}/seat`, { method: "POST", headers, body });
}

test("security headers cover pages, static assets, and backend errors through an HTTPS proxy", async t => {
    const url = await startApp(t);
    const authority = new URL(url).host;
    for (const [path, status] of [["/", 200], ["/game.css", 200], ["/vendor/signalr.js", 200], ["/admin/games", 404]]) {
        const response = await fetch(`${url}${path}`, { headers: { "X-Forwarded-Proto": "https" } });
        assert.equal(response.status, status, path);
        assert.equal(response.headers.get("x-content-type-options"), "nosniff", path);
        assert.equal(response.headers.get("referrer-policy"), "no-referrer", path);
        assert.ok(response.headers.get("permissions-policy"), path);
        assert.equal(response.headers.get("content-security-policy"), null, path);
        const policy = response.headers.get("content-security-policy-report-only");
        assert.ok(policy?.includes(`connect-src 'self' data: wss://${authority};`), path);
        await response.arrayBuffer();
    }
});

async function markReady(...browsers) {
    for (const { client } of browsers) {
        assert.equal(await client.invoke("SetReady", true), null);
    }
}

test("two games have separate rosters, host controls, notifications, and deadlines", { timeout: 25_000 }, async t => {
    const url = await startApp(t);
    const first = await createRoom(url);
    const second = await createRoom(url);
    assert.notEqual(first, second);
    const missing = await fetch(`${url}/rooms/00000000000000000000000000000000`);
    assert.equal(missing.status, 404);
    const join = await fetch(`${url}/?code=${second.split("/").at(-1)}`, { redirect: "manual" });
    assert.equal(join.headers.get("location"), second);

    const proxiedPage = await new Promise((resolve, reject) => {
        const headers = { Host: "fibbage.example.test", "X-Forwarded-Proto": "https" };
        httpGet(`${url}${first}`, { headers }, async response => {
            try {
                let html = "";
                response.setEncoding("utf8");
                for await (const chunk of response) html += chunk;
                resolve({ status: response.statusCode, html });
            } catch (error) { reject(error); }
        }).on("error", reject);
    });
    assert.equal(proxiedPage.status, 200);
    assert.ok(proxiedPage.html.includes(`https://fibbage.example.test${first}`));
    const proxiedSeat = await fetch(`${url}${first}/seat`, {
        method: "POST", headers: { "X-Fibbage-Seat": "1", "X-Forwarded-Proto": "https" }
    });
    assert.equal(proxiedSeat.status, 200);
    assert.match(proxiedSeat.headers.getSetCookie().join("; "), /; secure/i);

    const browsers = [];
    async function joinRoom(path, name, cookie) {
        const browser = await openRoom(url, path, cookie);
        browsers.push(browser);
        assert.equal(await browser.client.invoke("Join", name), null);
        return browser;
    }

    try {
        const one = await joinRoom(first, "First host");
        const firstGuest = await joinRoom(first, "First guest");
        const firstPlayer = await joinRoom(first, "First player");
        await markReady(one, firstGuest, firstPlayer);
        assert.ok(one.html.includes(`${url}${first}`));
        assert.match(one.html, /id="lobby-title">Lobby<\/h2>\s*<button id="ready"[^>]*>Mark ready<\/button>/);
        // Drain this room's join notifications on the connection being observed.
        await one.client.invoke("GetState");
        let foreignUpdates = 0;
        const countUpdates = () => { foreignUpdates++; };
        one.client.on("StateChanged", countUpdates);
        const two = await joinRoom(second, "Second host", one.cookie);
        const secondGuest = await joinRoom(second, "Second guest");
        const secondPlayer = await joinRoom(second, "Second player");
        await markReady(two, secondGuest, secondPlayer);
        assert.ok(two.html.includes(`${url}${second}`));
        assert.equal(await two.client.invoke("SetRounds", 1), null);
        assert.equal(await two.client.invoke("Start"), null);
        const secondWriting = await waitForPhase(two, "Writing");
        assert.equal(secondWriting.totalRounds, 1);
        assert.deepEqual(secondWriting.players.map(player => player.name).sort(), ["Second guest", "Second host", "Second player"]);
        assert.equal(secondWriting.you, secondWriting.host);
        const lobby = await one.client.invoke("GetState");
        assert.equal(lobby.phase, "Lobby");
        assert.notEqual(lobby.you, secondWriting.you);
        assert.equal(lobby.you, lobby.host);
        assert.deepEqual(lobby.players.map(player => player.name).sort(), ["First guest", "First host", "First player"]);
        assert.equal(foreignUpdates, 0);
        one.client.off("StateChanged", countUpdates);

        assert.equal(await one.client.invoke("SetRounds", 5), null);
        assert.equal(await one.client.invoke("Start"), null);
        const firstWriting = await waitForPhase(one, "Writing");
        assert.equal(firstWriting.totalRounds, 5);
        assert.equal((await two.client.invoke("GetState")).phase, "Writing");
        assert.equal(await one.client.invoke("SubmitBluff", 1, "An isolated bluff"), null);
        assert.equal((await two.client.invoke("GetState")).submitted, false);

        await one.client.stop();
        const refreshedHost = await openRoom(url, first, one.cookie);
        browsers.push(refreshedHost);
        assert.equal(await refreshedHost.client.invoke("Join", "First host"), null);
        const refreshedState = await refreshedHost.client.invoke("GetState");
        assert.equal(refreshedState.host, refreshedState.you);
        assert.equal(refreshedState.hostOwnerId, refreshedState.you);
        assert.equal(refreshedState.hostGraceDeadlineUtc, null);
        assert.equal(refreshedState.hostHistory.at(-1).reason, "OwnerReturned");

        const firstGuestState = await firstGuest.client.invoke("GetState");
        assert.equal(await refreshedHost.client.invoke("TransferHost", firstGuestState.you), null);
        const transferred = await firstGuest.client.invoke("GetState");
        assert.equal(transferred.host, transferred.you);
        assert.equal(transferred.hostOwnerId, transferred.you);
        assert.equal(transferred.hostHistory.at(-1).reason, "Transferred");

        assert.equal(await firstGuest.client.invoke("RelinquishHost"), null);
        const relinquished = await firstGuest.client.invoke("GetState");
        assert.notEqual(relinquished.host, relinquished.you);
        assert.equal(relinquished.hostOwnerId, relinquished.host);
        assert.equal(relinquished.hostHistory.at(-1).reason, "Relinquished");
    } finally {
        await Promise.all(browsers.map(({ client }) => client.stop()));
    }
});

async function waitForState(browser, matches, description, { readCurrent = true, timeout = 35_000 } = {}) {
    const { client } = browser;
    let update;
    let rejectUpdate;
    const reached = new Promise((resolve, reject) => {
        rejectUpdate = reject;
        update = async () => {
            try {
                const state = await client.invoke("GetState");
                if (matches(state)) resolve(state);
            } catch (error) {
                reject(error);
            }
        };
    });
    client.on("StateChanged", update);
    const timer = setTimeout(() => rejectUpdate(new Error(`Never reached ${description}`)), timeout);
    try {
        if (readCurrent) void update();
        return await reached;
    } finally {
        clearTimeout(timer);
        client.off("StateChanged", update);
    }
}

const waitForPhase = (browser, phase) => waitForState(browser, state => state.phase === phase, phase);

test("question history is shared by rooms and survives a server restart", { timeout: 25_000 }, async t => {
    const directory = await mkdtemp(join(tmpdir(), "fibbage-history-smoke-"));
    t.after(() => rm(directory, { recursive: true, force: true }));
    const config = { QuestionHistory__Directory: directory };
    const historyPath = join(directory, "question-history.json");
    const shown = new Set();

    async function startGame(url) {
        const room = await createRoom(url);
        const browsers = [];
        try {
            for (const name of ["Host", "Guest", "Player"]) {
                const browser = await openRoom(url, room);
                browsers.push(browser);
                assert.equal(await browser.client.invoke("Join", name), null);
            }
            await markReady(...browsers);
            const host = browsers[0].client;
            assert.equal(await host.invoke("Start"), null);
            const view = await host.invoke("GetState");
            assert.equal(view.phase, "Question");
            return view.prompt.trim();
        } finally {
            await Promise.all(browsers.map(({ client }) => client.stop()));
        }
    }

    await t.test("concurrent rooms record only the two prompts they showed", async t => {
        const url = await startApp(t, config);
        const prompts = await Promise.all([startGame(url), startGame(url)]);
        const saved = JSON.parse(await readFile(historyPath, "utf8"));
        for (const prompt of prompts) shown.add(prompt);
        assert.equal(shown.size, 2);
        assert.deepEqual(new Set(Object.keys(saved)), shown);
    });

    await t.test("a room started after restart avoids both prompts", async t => {
        const url = await startApp(t, config);
        const prompt = await startGame(url);
        const saved = JSON.parse(await readFile(historyPath, "utf8"));
        assert.equal(shown.has(prompt), false);
        assert.equal(Object.keys(saved).length, 3);
    });
});

test("operators can monitor a round with duplicate bluffs and a correct variant without taking a seat", { timeout: 45_000 }, async t => {
    const browsers = [];
    t.after(async () => { await Promise.all(browsers.map(({ client }) => client.stop())); });
    const key = "a".repeat(64);
    const url = await startApp(t, { OperatorDashboard__ProxyKey: key });
    const scheduledPath = await createRoom(url);
    const playingPath = await createRoom(url);
    const dashboard = "/admin/games";
    const scheduledObserver = `${dashboard}/${scheduledPath.split("/").at(-1)}`;
    const observer = `${dashboard}/${playingPath.split("/").at(-1)}`;
    const snapshot = "?handler=Snapshot";
    for (const path of [dashboard, dashboard + snapshot, observer, observer + snapshot, observer.replace("/admin", "/Admin")]) {
        const denied = await fetch(url + path);
        assert.equal(denied.status, 404);
    }

    async function read(path) {
        const response = await fetch(url + path, { headers: { "X-Fibbage-Operator-Key": key } });
        assert.equal(response.status, 200);
        assert.match(response.headers.get("cache-control"), /no-store/);
        assert.equal(response.headers.get("set-cookie"), null);
        const html = await response.text();
        assert.ok(!html.includes(key));
        return html;
    }

    async function joinRoom(path, name) {
        const browser = await openRoom(url, path);
        browsers.push(browser);
        assert.equal(await browser.client.invoke("Join", name), null);
        return browser;
    }

    const scheduled = await joinRoom(scheduledPath, "Scheduled host");
    const startsAt = new Date(Date.now() + 300_000).toISOString();
    assert.equal(await scheduled.client.invoke("ScheduleStart", startsAt), null);
    const host = await joinRoom(playingPath, "Host <b>");
    assert.match(host.html, /src="\/game\.js\?v=[\w-]+"/);
    const guest = await joinRoom(playingPath, "Guest");
    const third = await joinRoom(playingPath, "Third");
    await markReady(host, guest, third);
    assert.equal(await host.client.invoke("SetRounds", 1), null);
    assert.equal(await host.client.invoke("Start"), null);
    const writing = await waitForPhase(host, "Writing");
    const list = await read(dashboard);
    assert.match(list, /Host &lt;b&gt;/);
    assert.match(list, /Scheduled host/);
    assert.ok(list.indexOf(observer) < list.indexOf(scheduledObserver));
    assert.match(await read(dashboard + snapshot), /Writing bluffs/);
    const observerPage = await read(observer);
    assert.match(observerPage, /Observer/);
    assert.match(observerPage, /href="\/admin\/games">Back to all games/);
    assert.doesNotMatch(observerPage, /class="player-complete"/);

    const bluff = "An office chair <script>";
    assert.equal(await host.client.invoke("SubmitBluff", 1, bluff), null);
    const observing = await read(observer + snapshot);
    assert.ok(observing.includes(writing.category));
    assert.match(observing, /An office chair &lt;script&gt;/);
    assert.doesNotMatch(observing, /An office chair <script>|<form/);
    const bluffCheck = /<strong>Host &lt;b&gt;<\/strong>[^<]*<span class="player-complete"[^>]*aria-label="Bluff submitted"[^>]*>(?:✓|&#x2713;)<\/span>/;
    assert.match(observing, bluffCheck);
    assert.match(await read(observer), bluffCheck);
    assert.equal([...observing.matchAll(/class="player-complete"/g)].length, 1);
    const playerView = await guest.client.invoke("GetState");
    assert.deepEqual(playerView.answers, []);
    assert.equal(playerView.players.length, 3);

    assert.equal(await guest.client.invoke("SubmitBluff", 1, `  ${bluff.toUpperCase()}  `), null);
    const duplicateSubmitted = await guest.client.invoke("GetState");
    assert.equal(duplicateSubmitted.submitted, true);
    assert.deepEqual(duplicateSubmitted.answers, []);

    const questionData = await readFile(new URL("./Data/questions.json", import.meta.url), "utf8");
    const question = JSON.parse(questionData).find(question => question.prompt === writing.prompt);
    assert.ok(question?.alternateAnswers?.length);
    assert.equal(await third.client.invoke("SubmitBluff", 1, `  ${question.alternateAnswers[0]}  `), null);
    const variantVoting = await third.client.invoke("GetState");
    assert.equal(variantVoting.submitted, true);
    assert.equal(variantVoting.phase, "Voting");
    assert.deepEqual(variantVoting.answers.map(answer => answer.text).sort(), [bluff, question.correctAnswer].sort());
    assert.equal(variantVoting.correctAnswerId, null);
    assert.ok(variantVoting.answers.every(answer => answer.authorIds.length === 0));

    const truth = variantVoting.answers.find(answer => answer.text === question.correctAnswer);
    const sharedBluff = variantVoting.answers.find(answer => answer.text === bluff);
    assert.equal(truth.canVote, true);
    const guestVoting = await guest.client.invoke("GetState");
    assert.equal(guestVoting.answers.find(answer => answer.id === sharedBluff.id).canVote, false);
    assert.ok(await guest.client.invoke("CastVote", 1, sharedBluff.id));
    assert.doesNotMatch(await read(observer + snapshot), /class="player-complete"/);

    assert.equal(await host.client.invoke("CastVote", 1, truth.id), null);
    const voting = await read(observer + snapshot);
    assert.match(voting, /<strong>Host &lt;b&gt;<\/strong>[^<]*<span class="player-complete"[^>]*aria-label="Vote recorded"[^>]*>(?:✓|&#x2713;)<\/span>/);
    assert.equal([...voting.matchAll(/class="player-complete"/g)].length, 1);
    assert.equal(await guest.client.invoke("CastVote", 1, truth.id), null);
    assert.equal(await third.client.invoke("CastVote", 1, sharedBluff.id), null);
    const revealed = await host.client.invoke("GetState");
    assert.equal(revealed.phase, "Reveal");
    assert.equal(revealed.correctAnswerId, truth.id);
    assert.deepEqual(revealed.answers.find(answer => answer.id === sharedBluff.id).authorIds, [writing.you, guestVoting.you]);
    assert.deepEqual(revealed.players.map(({ name, roundPoints, fooled }) => [name, roundPoints, fooled]), [
        ["Host <b>", 1500, 1], ["Guest", 1500, 1], ["Third", 0, 0]
    ]);
    const reveal = await read(observer + snapshot);
    assert.match(reveal, /Correct answer/);
    assert.match(reveal, /1500/);
    assert.doesNotMatch(reveal, /class="player-complete"/);
});

test("the room display refreshes without exposing bluffs or unrevealed votes", { timeout: 30_000 }, async t => {
    const clients = [];
    t.after(async () => { await Promise.all(clients.map(client => client.stop())); });
    const key = "a".repeat(64);
    const url = await startApp(t, { OperatorDashboard__ProxyKey: key });
    const room = await createRoom(url);
    const observer = room.replace("/rooms/", "/admin/games/");
    const display = `${observer}/display`;
    const snapshot = `${display}?handler=Snapshot`;
    const updates = `${display}/updates`;
    const headers = { "X-Fibbage-Operator-Key": key };
    for (const path of [display, snapshot]) {
        assert.equal((await fetch(url + path)).status, 404);
    }
    assert.equal((await fetch(`${url}${updates}/negotiate?negotiateVersion=1`, { method: "POST" })).status, 404);
    assert.equal((await fetch(url + updates)).status, 404);

    async function read(path) {
        const response = await fetch(url + path, { headers });
        assert.equal(response.status, 200);
        assert.equal(response.headers.get("set-cookie"), null);
        assert.match(response.headers.get("cache-control"), /no-store/);
        const html = await response.text();
        assert.doesNotMatch(html, /Private bluff (?:alfa|bravo|charlie)/);
        return html;
    }

    const observerPage = await read(observer);
    assert.ok(observerPage.includes(display));
    const lobby = await read(display);
    assert.ok(lobby.includes(`data-updates-url="${updates}"`));
    assert.match(lobby, /No players have joined/);

    async function join(name) {
        const browser = await openRoom(url, room);
        clients.push(browser.client);
        assert.equal(await browser.client.invoke("Join", name), null);
        return browser;
    }

    const host = await join("Host");
    const guest = await join("Guest");
    const third = await join("Third");
    await markReady(host, guest, third);
    assert.equal(await host.client.invoke("SetRounds", 1), null);

    const live = new HubConnectionBuilder().withUrl(url + updates, { headers }).build();
    clients.push(live);
    await live.start();
    await assert.rejects(live.invoke("GetState"), /Method does not exist/);

    function nextUpdate() {
        return new Promise(resolve => {
            const receive = (...args) => {
                live.off("StateChanged", receive);
                resolve(args);
            };
            live.on("StateChanged", receive);
        });
    }

    const notified = nextUpdate();
    assert.equal(await host.client.invoke("Start"), null);
    assert.deepEqual(await notified, []);

    const writing = await waitForPhase(host, "Writing");
    assert.doesNotMatch(await read(snapshot), /class="display-input-badge"/);
    const bluffUpdate = nextUpdate();
    assert.equal(await host.client.invoke("SubmitBluff", 1, "Private bluff alfa"), null);
    assert.deepEqual(await bluffUpdate, []);
    const writingSnapshot = await read(snapshot);
    assert.ok(writingSnapshot.includes(writing.category));
    assert.match(writingSnapshot, /<progress[^>]*max="30000"/);
    assert.doesNotMatch(writingSnapshot, /Correct answer|Vote outcome/);
    assert.match(writingSnapshot, /Host\s*<span class="display-input-badge">Entered Bluff<\/span>/);
    assert.equal([...writingSnapshot.matchAll(/class="display-input-badge"/g)].length, 1);
    assert.equal(await guest.client.invoke("SubmitBluff", 1, "Private bluff bravo"), null);
    assert.equal(await third.client.invoke("SubmitBluff", 1, "Private bluff charlie"), null);
    const voting = await waitForPhase(host, "Voting");
    const data = await readFile(new URL("./Data/questions.json", import.meta.url), "utf8");
    const question = JSON.parse(data).find(entry => entry.prompt === voting.prompt);
    const truth = voting.answers.find(answer => answer.text === question.correctAnswer);
    const otherAnswer = voting.answers.find(answer => answer.text === "Private bluff alfa");
    assert.doesNotMatch(await read(snapshot), /class="display-input-badge"/);
    const voteUpdate = nextUpdate();
    assert.equal(await host.client.invoke("CastVote", 1, truth.id), null);
    assert.deepEqual(await voteUpdate, []);
    const votingSnapshot = await read(snapshot);
    assert.match(votingSnapshot, /<progress[^>]*max="20000"/);
    assert.doesNotMatch(votingSnapshot, /Correct answer|Vote outcome/);
    assert.match(votingSnapshot, /Host\s*<span class="display-input-badge">Voted<\/span>/);
    assert.equal([...votingSnapshot.matchAll(/class="display-input-badge"/g)].length, 1);
    assert.ok(!votingSnapshot.includes(truth.id));

    assert.equal(await guest.client.invoke("CastVote", 1, otherAnswer.id), null);
    assert.equal(await third.client.invoke("CastVote", 1, truth.id), null);
    const reveal = await read(snapshot);
    assert.match(reveal, /Correct answer/);
    assert.doesNotMatch(reveal, /class="display-input-badge"/);
    assert.match(reveal, /Host[\s\S]*?Correct[\s\S]*?Third[\s\S]*?Correct[\s\S]*?Guest[\s\S]*?Incorrect/);
    assert.ok(!reveal.includes(otherAnswer.id));
});

test("three browsers can play, reconnect, score, and start over", { timeout: 100_000 }, async t => {
    const url = await startApp(t);
    const roomPath = await createRoom(url);
    const openBrowser = cookie => openRoom(url, roomPath, cookie);

    const browsers = [];
    try {
        const vendor = await fetch(`${url}/vendor/signalr.js`);
        assert.equal(vendor.status, 200);
        assert.match(await vendor.text(), /HubConnectionBuilder/);
        const script = await fetch(`${url}/game.js`);
        assert.equal(script.status, 200);
        const logo = await fetch(`${url}/timtek-logo.png`);
        assert.equal(logo.headers.get("content-type"), "image/png");

        for (const name of ["Ada", "Grace"]) {
            const browser = await openBrowser();
            browsers.push(browser);
            assert.equal(await browser.client.invoke("Join", name), null);
        }

        const [host, guest] = browsers;
        const missedStart = new Date(Date.now() + 1500).toISOString();
        assert.equal(await host.client.invoke("ScheduleStart", missedStart), null);
        const missed = await waitForState(guest, state => state.scheduledStartMissed, "a missed start");
        assert.equal(missed.phase, "Lobby");
        assert.equal(missed.scheduledStart, null);

        const third = await openBrowser();
        browsers.push(third);
        assert.equal(await third.client.invoke("Join", "Katherine"), null);
        const lobby = await host.client.invoke("GetState");
        assert.equal(lobby.players.length, 3);
        assert.equal(lobby.you, lobby.host);
        assert.deepEqual(lobby.questionPacks.map(({ name, enabled }) => [name, enabled]), [
            ["General Trivia", true], ["Harry Potter", false], ["Dune", false], ["Star Wars", false], ["Star Trek", false],
            ["The Simpsons", false], ["Futurama", false], ["The Avengers", false], ["Astronomy", false],
            ["Electronics", false], ["Ocean Signal", false], ["Graphic Design", false],
            ["Christmas Edition", false]
        ]);
        assert.ok(lobby.questionPackCounts.astronomy >= 500, "Astronomy should have at least 500 questions");
        assert.ok(lobby.questionPacks.every(pack => Object.keys(pack).sort().join(",") === "enabled,id,name"));
        assert.ok(await guest.client.invoke("Start"));
        assert.ok(await guest.client.invoke("SetRounds", 1));
        assert.ok(await guest.client.invoke("SetPackEnabled", "star-wars", true));
        assert.ok(await host.client.invoke("SetPackEnabled", "general", false));
        const packInGuestLobby = waitForState(guest, state => state.questionPacks.some(pack =>
            pack.id === "star-wars" && pack.enabled), "the Star Wars pack", { readCurrent: false });
        const enableStarWars = host.client.invoke("SetPackEnabled", "star-wars", true);
        const [, packError] = await Promise.all([packInGuestLobby, enableStarWars]);
        assert.equal(packError, null);
        assert.equal(await host.client.invoke("SetPackEnabled", "general", false), null);
        await markReady(host, guest);
        assert.match(await host.client.invoke("Start"), /three connected players must be ready/);
        await markReady(third);
        const unready = await openBrowser();
        browsers.push(unready);
        assert.equal(await unready.client.invoke("Join", "Not ready"), null);
        const unreadySeat = await prepareSeat(url, roomPath, unready.cookie);
        assert.equal(unreadySeat.status, 200);
        const { recoveryCode } = await unreadySeat.json();
        assert.match(recoveryCode, /^[0-9a-f]{32}$/);
        const manualRounds = waitForState(guest, state => state.totalRounds === 1, "one planned round", { readCurrent: false });
        const manualChange = host.client.invoke("SetRounds", 1);
        const [manualLobby, manualError] = await Promise.all([manualRounds, manualChange]);
        assert.equal(manualError, null);
        assert.equal(manualLobby.phase, "Lobby");
        assert.equal(await host.client.invoke("Start"), null);
        const excluded = await unready.client.invoke("GetState");
        assert.equal(excluded.you, null);
        assert.equal(excluded.players.length, 3);
        assert.match(await unready.client.invoke("Join", "Not ready"), /game is in progress/i);
        assert.equal((await prepareSeat(url, roomPath, null, recoveryCode)).status, 400);
        const writing = await waitForPhase(host, "Writing");
        assert.ok(writing.prompt);
        assert.equal(writing.category, "Star Wars");
        assert.equal(writing.totalRounds, 1);
        assert.deepEqual(writing.answers, []);
        assert.equal(await host.client.invoke("SubmitBluff", 1, "A particularly convincing office chair"), null);
        assert.equal(await guest.client.invoke("SubmitBluff", 1, "A miniature traffic cone"), null);
        const writingProgress = await third.client.invoke("GetState");
        assert.deepEqual(writingProgress.players.filter(player => player.inputComplete).map(player => player.name), ["Ada", "Grace"]);
        assert.deepEqual(writingProgress.answers, []);

        const originalSeat = await third.client.invoke("GetState");
        await third.client.stop();
        const returning = await openBrowser(third.cookie);
        browsers.push(returning);
        assert.equal((await returning.client.invoke("GetState")).you, originalSeat.you);

        const voting = await waitForPhase(host, "Voting");
        assert.equal(voting.answers.length, 3);
        assert.equal(voting.correctAnswerId, null);
        assert.ok(voting.answers.every(answer => answer.authorIds.length === 0));
        const hostBluff = voting.answers.find(answer => !answer.canVote);
        const real = voting.answers.find(answer => ![
            "A particularly convincing office chair", "A miniature traffic cone"
        ].includes(answer.text));
        assert.ok(await host.client.invoke("CastVote", 1, hostBluff.id));
        assert.equal(await guest.client.invoke("CastVote", 1, real.id), null);
        const votingProgress = await host.client.invoke("GetState");
        assert.deepEqual(votingProgress.players.filter(player => player.inputComplete).map(player => player.name), ["Grace"]);
        assert.deepEqual(votingProgress.choices, []);
        assert.equal(await returning.client.invoke("CastVote", 1, hostBluff.id), null);

        const reveal = await waitForPhase(host, "Reveal");
        assert.equal(reveal.correctAnswerId, real.id);
        assert.equal(reveal.choices.find(choice => choice.playerId === lobby.you).answerId, null);
        const leaderboard = await waitForPhase(host, "Finished");
        assert.deepEqual(leaderboard.players.map(player => [player.name, player.score]), [
            ["Grace", 1000], ["Ada", 0], ["Katherine", -500]
        ]);
        assert.equal(await host.client.invoke("Reset"), null);
        const reopened = await host.client.invoke("GetState");
        assert.equal(reopened.phase, "Lobby");
        assert.deepEqual(reopened.questionPacks.filter(pack => pack.enabled).map(pack => pack.id), ["star-wars"]);

        await markReady(host, guest, returning);
        const nextStart = new Date(Date.now() + 5000).toISOString();
        assert.equal(await host.client.invoke("ScheduleStart", nextStart), null);
        const scheduled = await guest.client.invoke("GetState");
        assert.equal(scheduled.phase, "Lobby");
        assert.equal(Date.parse(scheduled.scheduledStart.startsAtUtc), Date.parse(nextStart));
        const scheduledRounds = waitForState(guest, state => state.totalRounds === 5, "five scheduled rounds", { readCurrent: false });
        const scheduledChange = host.client.invoke("SetRounds", 5);
        const [updated, scheduledError] = await Promise.all([scheduledRounds, scheduledChange]);
        assert.equal(scheduledError, null);
        assert.equal(updated.phase, "Lobby");
        assert.deepEqual(updated.scheduledStart, scheduled.scheduledStart);
        assert.equal(await host.client.invoke("SetPackEnabled", "astronomy", true), null);
        assert.equal(await host.client.invoke("SetPackEnabled", "star-wars", false), null);
        const started = await waitForPhase(guest, "Question");
        assert.equal(started.totalRounds, 5);
        assert.equal(started.category, "Astronomy");
        assert.equal(started.scheduledStart, null);
        assert.ok(await host.client.invoke("SetRounds", 10));
        assert.ok(await host.client.invoke("SetPackEnabled", "star-trek", true));
    } finally {
        await Promise.all(browsers.map(({ client }) => client.stop()));
    }
});
