"use strict";

const svgNamespace = "http://www.w3.org/2000/svg";
const refreshStatus = document.getElementById("metrics-status");
const snapshotUrl = new URL("/admin/metrics", window.location.origin);
snapshotUrl.searchParams.set("handler", "Snapshot");
const localTime = new Intl.DateTimeFormat(undefined, { dateStyle: "short", timeStyle: "medium" });
const chartTime = new Intl.DateTimeFormat(undefined, { timeStyle: "medium" });
const phaseLabels = {
    Lobby: "Lobby",
    Question: "Question",
    Writing: "Writing",
    Voting: "Voting",
    Reveal: "Reveal",
    Intermission: "Intermission",
    Finished: "Finished"
};

function updateCapacity(name, value, maximum) {
    const meter = document.getElementById(`${name}-meter`);
    meter.max = maximum;
    meter.value = value;
    document.getElementById(`${name}-total`).textContent = value.toLocaleString();
    document.getElementById(`${name}-limit`).textContent = maximum.toLocaleString();
}

function svgElement(name, attributes = {}, textContent = "") {
    const element = document.createElementNS(svgNamespace, name);
    for (const [attribute, value] of Object.entries(attributes)) element.setAttribute(attribute, value);
    element.textContent = textContent;
    return element;
}

function drawLineChart(chartId, samples, key, maximum, formatter) {
    const chart = document.getElementById(chartId);
    chart.replaceChildren();
    const values = samples.map((sample, index) => ({ index, value: sample[key] }))
        .filter(point => Number.isFinite(point.value));
    if (values.length === 0) {
        chart.setAttribute("aria-label", `${chart.dataset.metricLabel}; waiting for samples`);
        chart.append(svgElement("text", { x: 160, y: 49, class: "empty-chart", "text-anchor": "middle" }, "Waiting for samples"));
        return;
    }

    const width = 320;
    const height = 90;
    const left = 76;
    const right = 6;
    const top = 13;
    const bottom = 10;
    const plotWidth = width - left - right;
    const plotHeight = height - top - bottom;
    const scale = Math.max(maximum, 1);
    for (const ratio of [0, 0.5, 1]) {
        const y = top + plotHeight * ratio;
        chart.append(svgElement("line", {
            x1: left, y1: y, x2: width - right, y2: y, class: "chart-gridline"
        }));
        if (ratio === 0.5) continue;
        chart.append(svgElement("text", {
            x: left - 6, y: y + 4, class: "chart-axis-label", "text-anchor": "end"
        }, formatter(scale * (1 - ratio))));
    }

    const path = values.map((point, index) => {
        const x = left + (samples.length < 2 ? 0 : point.index / (samples.length - 1) * plotWidth);
        const y = top + plotHeight - Math.max(0, point.value) / scale * plotHeight;
        return `${index === 0 ? "M" : "L"}${x},${y}`;
    }).join(" ");
    chart.setAttribute("aria-label", `${chart.dataset.metricLabel}; latest ${formatter(values[values.length - 1].value)}`);
    chart.append(svgElement("path", { d: path, class: "chart-line" }));
    if (values.length === 1) {
        const x = left + (samples.length < 2 ? 0 : values[0].index / (samples.length - 1) * plotWidth);
        const y = top + plotHeight - Math.max(0, values[0].value) / scale * plotHeight;
        chart.append(svgElement("circle", { cx: x, cy: y, r: 3, class: "chart-point" }));
    }
}

function maximumValue(samples, key) {
    return Math.max(1, ...samples.map(sample => Number(sample[key]) || 0));
}

function renderPhaseBreakdown(phases, activeRooms) {
    const breakdown = document.getElementById("phase-breakdown");
    const rows = phases.map(phase => {
        const row = document.createElement("li");
        const label = document.createElement("span");
        label.textContent = phaseLabels[phase.phase] ?? phase.phase;
        const meter = document.createElement("meter");
        meter.className = "metric-meter";
        meter.setAttribute("aria-hidden", "true");
        meter.max = Math.max(activeRooms, 1);
        meter.value = phase.count;
        const count = document.createElement("strong");
        count.textContent = phase.count.toLocaleString();
        row.append(label, meter, count);
        return row;
    });
    breakdown.replaceChildren(...rows);
}

function formatBytes(bytes) {
    return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
}

function formatUptime(seconds) {
    const days = Math.floor(seconds / 86400);
    const hours = Math.floor(seconds % 86400 / 3600);
    const minutes = Math.floor(seconds % 3600 / 60);
    return days > 0 ? `${days}d ${hours}h ${minutes}m` : `${hours}h ${minutes}m`;
}

function render(snapshot) {
    const current = snapshot.current;
    const history = snapshot.history;
    updateCapacity("rooms", current.activeRooms, snapshot.maximumRooms);
    updateCapacity("connections", current.signalRConnections, snapshot.maximumConnections);
    document.getElementById("players-total").textContent = current.onlinePlayers.toLocaleString();
    document.getElementById("working-set-current").textContent = formatBytes(current.workingSetBytes);
    document.getElementById("process-uptime").textContent = formatUptime(snapshot.uptimeSeconds);

    const cpu = current.cpuPercentage;
    document.getElementById("cpu-current").textContent = cpu === null ? "\u2014" : `${cpu.toFixed(1)}%`;
    document.getElementById("cpu-caption").textContent = cpu === null
        ? "Waiting for a second sample" : "of total processor capacity";

    renderPhaseBreakdown(current.roomsByPhase, current.activeRooms);
    drawLineChart("rooms-chart", history, "activeRooms", maximumValue(history, "activeRooms"), formatCount);
    drawLineChart("players-chart", history, "onlinePlayers", maximumValue(history, "onlinePlayers"), formatCount);
    drawLineChart("connections-chart", history, "signalRConnections", maximumValue(history, "signalRConnections"), formatCount);
    drawLineChart("cpu-chart", history, "cpuPercentage", 100, value => `${value.toFixed(0)}%`);
    drawLineChart("memory-chart", history, "workingSetBytes", maximumValue(history, "workingSetBytes"), formatBytes);

    const first = new Date(history[0].sampledAtUtc);
    const last = new Date(history[history.length - 1].sampledAtUtc);
    document.getElementById("metrics-range").textContent = chartTime.formatRange(first, last);
    refreshStatus.dataset.state = "live";
    refreshStatus.textContent = `Last sample: ${localTime.format(new Date(current.sampledAtUtc))}. Refreshing every five seconds.`;
}

function formatCount(count) {
    return count.toLocaleString();
}

async function refresh() {
    try {
        const response = await fetch(snapshotUrl, {
            cache: "no-store", redirect: "error", signal: AbortSignal.timeout(10000)
        });
        if ([401, 403, 404].includes(response.status)) {
            refreshStatus.dataset.state = "stale";
            refreshStatus.textContent = "Operator access is no longer available.";
            return;
        }
        if (!response.ok) throw new Error(`Refresh returned HTTP ${response.status}`);
        render(await response.json());
    } catch (error) {
        refreshStatus.dataset.state = "stale";
        refreshStatus.textContent = "Could not refresh metrics. Retrying.";
        console.warn("Could not refresh operator metrics.", error);
    } finally {
        window.setTimeout(refresh, 5000);
    }
}

refresh();
