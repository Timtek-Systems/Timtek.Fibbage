"use strict";

const svgNamespace = "http://www.w3.org/2000/svg";
const refreshStatus = document.getElementById("metrics-status");
const snapshotUrl = new URL("/admin/metrics", window.location.origin);
snapshotUrl.searchParams.set("handler", "Snapshot");
const localTime = new Intl.DateTimeFormat(undefined, { dateStyle: "short", timeStyle: "medium" });
const gaugeCircumference = 2 * Math.PI * 44;
const phaseLabels = {
    Lobby: "Lobby",
    Question: "Question",
    Writing: "Writing",
    Voting: "Voting",
    Reveal: "Reveal",
    Intermission: "Intermission",
    Finished: "Finished"
};

function updateGauge(name, value, maximum, displayValue) {
    const circle = document.querySelector(`[data-gauge="${name}"]`);
    const progress = value === null || maximum <= 0 ? 0 : Math.max(0, Math.min(1, value / maximum));
    circle.style.strokeDasharray = `${gaugeCircumference}`;
    circle.style.strokeDashoffset = `${gaugeCircumference * (1 - progress)}`;
    circle.closest("svg").setAttribute("aria-label", `${displayValue} of ${maximum.toLocaleString()}`);
    document.getElementById(`${name}-gauge-value`).textContent = displayValue;
}

function svgElement(name, attributes = {}, textContent = "") {
    const element = document.createElementNS(svgNamespace, name);
    for (const [attribute, value] of Object.entries(attributes)) element.setAttribute(attribute, value);
    element.textContent = textContent;
    return element;
}

function drawLineChart(chartId, rangeId, samples, key, maximum, formatter) {
    const chart = document.getElementById(chartId);
    const range = document.getElementById(rangeId);
    chart.replaceChildren();
    const values = samples.map((sample, index) => ({ index, value: sample[key] }))
        .filter(point => Number.isFinite(point.value));
    if (values.length === 0) {
        chart.append(svgElement("text", { x: 320, y: 125, class: "empty-chart" }, "Waiting for samples"));
        range.textContent = "";
        return;
    }

    const width = 640;
    const height = 250;
    const left = 54;
    const right = 12;
    const top = 14;
    const bottom = 28;
    const plotWidth = width - left - right;
    const plotHeight = height - top - bottom;
    const scale = Math.max(maximum, 1);
    for (let index = 0; index <= 4; index++) {
        const ratio = index / 4;
        const y = top + plotHeight * ratio;
        chart.append(svgElement("line", {
            x1: left, y1: y, x2: width - right, y2: y, class: "chart-gridline"
        }));
        chart.append(svgElement("text", {
            x: left - 8, y: y + 4, class: "chart-axis-label", "text-anchor": "end"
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
        chart.append(svgElement("circle", { cx: x, cy: y, r: 4, class: "chart-point" }));
    }

    range.replaceChildren(
        document.createTextNode(localTime.format(new Date(samples[0].sampledAtUtc))),
        document.createTextNode(" to "),
        document.createTextNode(localTime.format(new Date(samples[samples.length - 1].sampledAtUtc))));
}

function maximumValue(samples, key) {
    return Math.max(1, ...samples.map(sample => Number(sample[key]) || 0));
}

function drawPhaseChart(phases) {
    const chart = document.getElementById("phase-chart");
    chart.replaceChildren();
    const width = 640;
    const height = 250;
    const top = 14;
    const bottom = 58;
    const plotHeight = height - top - bottom;
    const maximum = Math.max(1, ...phases.map(phase => phase.count));
    const step = width / Math.max(phases.length, 1);
    phases.forEach((phase, index) => {
        const barWidth = step * .58;
        const barHeight = phase.count / maximum * plotHeight;
        const x = index * step + (step - barWidth) / 2;
        const y = top + plotHeight - barHeight;
        chart.append(svgElement("rect", {
            x, y, width: barWidth, height: barHeight, rx: 4, class: "phase-bar"
        }));
        chart.append(svgElement("text", {
            x: index * step + step / 2, y: height - 31, class: "phase-label"
        }, phaseLabels[phase.phase] ?? phase.phase));
        chart.append(svgElement("text", {
            x: index * step + step / 2, y: y - 6, class: "phase-label"
        }, `${phase.count}`));
    });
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
    document.getElementById("rooms-total").textContent = current.activeRooms.toLocaleString();
    document.getElementById("rooms-limit").textContent = snapshot.maximumRooms.toLocaleString();
    document.getElementById("players-total").textContent = current.onlinePlayers.toLocaleString();
    document.getElementById("connections-total").textContent = current.signalRConnections.toLocaleString();
    document.getElementById("connections-limit").textContent = snapshot.maximumConnections.toLocaleString();
    document.getElementById("working-set-current").textContent = formatBytes(current.workingSetBytes);
    document.getElementById("process-uptime").textContent = formatUptime(snapshot.uptimeSeconds);

    updateGauge("rooms", current.activeRooms, snapshot.maximumRooms, current.activeRooms.toLocaleString());
    updateGauge("connections", current.signalRConnections, snapshot.maximumConnections, current.signalRConnections.toLocaleString());
    const cpu = current.cpuPercentage;
    updateGauge("cpu", cpu, 100, cpu === null ? "—" : `${cpu.toFixed(1)}%`);

    drawPhaseChart(current.roomsByPhase);
    drawLineChart("rooms-chart", "rooms-chart-range", snapshot.history, "activeRooms",
        maximumValue(snapshot.history, "activeRooms"), value => `${value.toFixed(0)}`);
    drawLineChart("players-chart", "players-chart-range", snapshot.history, "onlinePlayers",
        maximumValue(snapshot.history, "onlinePlayers"), value => `${value.toFixed(0)}`);
    drawLineChart("connections-chart", "connections-chart-range", snapshot.history, "signalRConnections",
        maximumValue(snapshot.history, "signalRConnections"), value => `${value.toFixed(0)}`);
    drawLineChart("cpu-chart", "cpu-chart-range", snapshot.history, "cpuPercentage", 100,
        value => `${value.toFixed(0)}%`);
    const maximumWorkingSet = Math.max(1, ...snapshot.history.map(point => point.workingSetBytes));
    drawLineChart("memory-chart", "memory-chart-range", snapshot.history, "workingSetBytes", maximumWorkingSet,
        value => formatBytes(value));

    refreshStatus.textContent = `Last sample: ${localTime.format(new Date(current.sampledAtUtc))}. Refreshing every five seconds.`;
}

async function refresh() {
    try {
        const response = await fetch(snapshotUrl, {
            cache: "no-store", redirect: "error", signal: AbortSignal.timeout(10000)
        });
        if ([401, 403, 404].includes(response.status)) {
            refreshStatus.textContent = "Operator access is no longer available.";
            return;
        }
        if (!response.ok) throw new Error(`Refresh returned HTTP ${response.status}`);
        render(await response.json());
    } catch (error) {
        refreshStatus.textContent = "Could not refresh metrics. Retrying.";
        console.warn("Could not refresh operator metrics.", error);
    } finally {
        window.setTimeout(refresh, 5000);
    }
}

refresh();
