import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { join } from "node:path";
import { test } from "node:test";
import { HubConnectionBuilder } from "@microsoft/signalr";

test("three browsers can play, reconnect, score, and start over", { timeout: 100_000 }, async t => {
    const dll = join("bin", "Debug", "net11.0", "Timtek.Fibbage.Web.dll");
    const app = spawn("dotnet", [dll, "--urls", "http://127.0.0.1:0"]);
    t.after(async () => {
        if (app.exitCode === null && app.signalCode === null) {
            const exited = once(app, "exit");
            app.kill();
            await exited;
        }
    });

    const url = await new Promise((resolve, reject) => {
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

    async function openBrowser(cookie) {
        const headers = cookie ? { Cookie: cookie } : {};
        const page = await fetch(url, { headers });
        assert.equal(page.status, 200);
        const html = await page.text();
        assert.match(html, /LAN Fibbage/);
        assert.match(html, /Timtek Systems/);
        cookie ??= page.headers.get("set-cookie").split(";")[0];
        const client = new HubConnectionBuilder()
            .withUrl(`${url}/game`, { headers: { Cookie: cookie } })
            .build();
        await client.start();
        return { client, cookie };
    }

    async function waitForPhase(browser, phase) {
        const { client } = browser;
        let update;
        let rejectUpdate;
        const reached = new Promise((resolve, reject) => {
            rejectUpdate = reject;
            update = async () => {
                try {
                    const state = await client.invoke("GetState");
                    if (state.phase === phase) resolve(state);
                } catch (error) {
                    reject(error);
                }
            };
        });
        client.on("StateChanged", update);
        const timer = setTimeout(() => rejectUpdate(new Error(`Never reached ${phase}`)), 35_000);
        try {
            void update();
            return await reached;
        } finally {
            clearTimeout(timer);
            client.off("StateChanged", update);
        }
    }

    const browsers = [];
    try {
        const vendor = await fetch(`${url}/vendor/signalr.js`);
        assert.equal(vendor.status, 200);
        assert.match(await vendor.text(), /HubConnectionBuilder/);
        const script = await fetch(`${url}/game.js`);
        assert.equal(script.status, 200);
        const logo = await fetch(`${url}/timtek-logo.png`);
        assert.equal(logo.headers.get("content-type"), "image/png");

        for (const name of ["Ada", "Grace", "Katherine"]) {
            const browser = await openBrowser();
            browsers.push(browser);
            assert.equal(await browser.client.invoke("Join", name), null);
        }

        const [host, guest, third] = browsers;
        const lobby = await host.client.invoke("GetState");
        assert.equal(lobby.players.length, 3);
        assert.equal(lobby.you, lobby.host);
        assert.ok(await guest.client.invoke("Start", 1));
        assert.equal(await guest.client.invoke("SetReady", true), null);
        assert.equal(await host.client.invoke("Start", 1), null);
        const writing = await waitForPhase(host, "Writing");
        assert.ok(writing.prompt);
        assert.deepEqual(writing.answers, []);
        assert.equal(await host.client.invoke("SubmitBluff", 1, "A particularly convincing office chair"), null);
        assert.equal(await guest.client.invoke("SubmitBluff", 1, "A miniature traffic cone"), null);

        const originalSeat = await third.client.invoke("GetState");
        await third.client.stop();
        const returning = await openBrowser(third.cookie);
        browsers.push(returning);
        assert.equal((await returning.client.invoke("GetState")).you, originalSeat.you);

        const voting = await waitForPhase(host, "Voting");
        assert.equal(voting.answers.length, 3);
        assert.equal(voting.correctAnswerId, null);
        assert.ok(voting.answers.every(answer => answer.authorId === null));
        const hostBluff = voting.answers.find(answer => !answer.canVote);
        const real = voting.answers.find(answer => ![
            "A particularly convincing office chair", "A miniature traffic cone"
        ].includes(answer.text));
        assert.ok(await host.client.invoke("CastVote", 1, hostBluff.id));
        assert.equal(await guest.client.invoke("CastVote", 1, real.id), null);
        assert.equal(await returning.client.invoke("CastVote", 1, hostBluff.id), null);

        const reveal = await waitForPhase(host, "Reveal");
        assert.equal(reveal.correctAnswerId, real.id);
        assert.equal(reveal.choices.find(choice => choice.playerId === lobby.you).answerId, null);
        const leaderboard = await waitForPhase(host, "Finished");
        assert.deepEqual(leaderboard.players.map(player => [player.name, player.score]), [
            ["Grace", 1000], ["Ada", 500], ["Katherine", 0]
        ]);
        assert.equal(await host.client.invoke("Reset"), null);
        assert.equal((await host.client.invoke("GetState")).phase, "Lobby");
    } finally {
        await Promise.all(browsers.map(({ client }) => client.stop()));
    }
});
