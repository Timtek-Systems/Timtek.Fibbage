const content = document.getElementById("operator-content");
const refreshStatus = document.getElementById("operator-status");
const snapshotUrl = new URL(window.location.href);
snapshotUrl.search = "";
snapshotUrl.hash = "";
snapshotUrl.searchParams.set("handler", "Snapshot");
const localTime = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "medium" });
let snapshotUtc;
let receivedAt;
let countdowns = [];

function updateCountdowns() {
    const now = snapshotUtc + performance.now() - receivedAt;
    for (const { element, deadline } of countdowns) {
        const seconds = Math.max(0, Math.ceil((deadline - now) / 1000));
        element.textContent = `${seconds}s`;
    }
}

function showSnapshot(snapshot) {
    snapshotUtc = Date.parse(snapshot.dataset.snapshotUtc);
    receivedAt = performance.now();
    for (const element of snapshot.querySelectorAll("[data-local-time]")) {
        element.textContent = localTime.format(new Date(element.dateTime));
    }
    countdowns = Array.from(snapshot.querySelectorAll("[data-countdown]"), element => ({
        element, deadline: Date.parse(element.dateTime)
    }));
    updateCountdowns();
    refreshStatus.textContent = `Last updated: ${localTime.format(snapshotUtc)}`;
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
    } finally {
        window.setTimeout(refresh, 5000);
    }
}

showSnapshot(content.firstElementChild);
window.setInterval(updateCountdowns, 250);
window.setTimeout(refresh, 5000);
