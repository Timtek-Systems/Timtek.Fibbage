# LAN Fibbage

A Timtek Systems bluffing game for 3–24 players per room, on the LAN or behind an HTTPS reverse proxy.

**Trusted office LAN:** You can run Fibbage as-is to play with co-workers on a
trusted local network. Players do not need accounts; anyone with an invite can
join an open lobby.

**Public internet:** Fibbage is not secure as a standalone internet-facing
service. It is designed to run behind an HTTPS reverse proxy such as
[Nginx Proxy Manager (NPM)](https://nginxproxymanager.com/). Expose the proxy,
not the Fibbage backend port. See [Deploy with Docker](#deploy-with-docker) for
proxy configuration.

See the [release notes](RELEASE_NOTES.md) for changes in each version.

## Run locally

**Prerequisite:** The .NET 11 SDK.

To build and run Fibbage from source, run this command in PowerShell from the
repository root:

```powershell
dotnet run --project .\src\Timtek.Fibbage.Web
```

The build downloads and verifies the pinned SignalR browser client when needed. A fresh
checkout needs internet access to restore dependencies, but building and running the game
do not require Node.js or npm.

Open `http://localhost:5080` and select **Create game**, then join the lobby. Share
the room using **Copy join link** or **Copy for Teams**. Players can open the link
directly or enter its room code under **Join game**. Anyone with the invite can join an
open lobby, so share it only with your group.

The QR code is off by default. To enable it, set `Invitations:ShowQrCode` to `true`
in `src\Timtek.Fibbage.Web\appsettings.json` (or in `appsettings.json` beside the
deployed app). The lobby then shows a scannable QR code and includes it in Teams
invites. If your messaging app drops the image, use the browser's **Copy image**
command or **Copy QR code** from the lobby on `localhost` to paste it separately.

**Separate phone Wi-Fi:** If company policy isolates phones from the office LAN,
they cannot join a game hosted on the office LAN. The QR code opens the same
address as the copied link; it does not make the host reachable. For office play,
open the copied link in a browser on a computer connected to the office LAN.

The game listens for LAN connections by default. Run it only on a trusted
network. If a device on the host's network can't open the link, check whether
the network or firewall blocks inbound TCP port `5080`. For play on the host
computer only, add `-- --urls http://localhost:5080` to the launch command.
The game does not need internet access after dependencies are installed.

The first player to join owns host. A short browser refresh or network interruption keeps
host controls reserved for that player for 60 seconds. If they do not reconnect in time,
the earliest connected player becomes acting host; the owner regains control automatically
when they reconnect with the same browser profile. The current host can explicitly transfer
ownership to a connected player or relinquish it to the next connected player.

Select **Mark ready** at the top of the lobby to take part. Players who aren't ready
when the game starts are removed from the roster and don't appear on the scoreboard.
If this removes the host, a ready, connected player takes over.

The host picks a round count and can start manually once three connected players are
ready, or choose a future date and time with **Schedule start**.
Under **Question packs**, the host can enable any combination of General Trivia, Harry
Potter, Dune, Star Wars, Star Trek, The Simpsons, Futurama, The Avengers, Astronomy, Electronics, Ocean Signal, Graphic Design, and Christmas Edition.
General Trivia starts enabled; each themed pack has at least 100 questions, and Astronomy
has more than 500. To play a single
theme, enable it first, then turn off General Trivia. At least one pack must stay enabled.

Everyone in the lobby sees the planned round count and enabled packs. The host can
change either until the game starts without changing the scheduled start time. Each game
draws questions from the combined pool of enabled packs without repeating a question within that game.
Across all rooms on the server, each round draws an unseen prompt when one is available,
otherwise it uses the least recently shown eligible prompt. The history survives restarts.
Adding or rewording prompts makes them fresh; moving a prompt between packs or changing
only its case or surrounding whitespace does not.
Pack choices carry over when the host returns to the lobby and can be changed for the next game.
The lobby shows a countdown and highlights **Mark ready** for unready players in the
final minute. If fewer than three connected players are ready when the countdown ends,
the lobby stays open and the host can reschedule or start manually when enough players
are ready. The host can replace or cancel a scheduled start, or start early.

Different rooms can play at the same time. **Play again with this group** reopens the
same room with its connected players and retains an offline host-owner seat; other offline
players may be dropped. A host-owner seat is never replaced when a full lobby reuses offline
seats. **Create game** starts a fresh lobby. Tabs in the same browser profile share one seat
per room. Reconnect using the same room link and browser profile. A sleeping tab reconnects
automatically when it wakes. If you close the tab, reopen the same room link in the same
browser profile to return to your seat without entering your name.

After joining, open **Seat recovery** to save your private code. If you lose your cookies
or open the link in another browser, enter that code under **Recover my seat** instead of
joining under a new name. Do not share this code with the invitation. It works only while
the room and seat still exist. Unoccupied rooms expire after 30 minutes, or 30 minutes
after their scheduled start if one is pending. Rooms do not survive server restarts. The
server supports up to 128 rooms and accepts up to 20 creation requests per minute across
the site.

### Preview the operator dashboards locally

From the repository root, run:

```powershell
.\Watch-Fibbage.ps1
```

Open [Server metrics](http://127.0.0.1:5081/admin/metrics) or the
[Game dashboard](http://127.0.0.1:5081/admin/games). To generate activity, create
a game at [the local home page](http://127.0.0.1:5081/). The watcher picks up
source changes without a release or Docker deployment. Use `dotnet run --project
.\src\Timtek.Fibbage.Web --launch-profile LocalOperator` for a one-off run.

The profile listens on loopback only. Preview access requires `Development`,
explicit opt-in, and no configured operator proxy key. The regular LAN and
deployed configurations still require the authenticated proxy for operator access.

## Build and verify

```powershell
dotnet build
& 'C:\NCrunch Console Tool\NCrunch.exe' Timtek.Fibbage.slnx /O NCrunchResults -NCrunchCacheStoragePath C:\NCrunchCache
```

For just the host-handoff spec:

```powershell
& 'C:\NCrunch Console Tool\NCrunch.exe' Timtek.Fibbage.slnx /O NCrunchResults -NCrunchCacheStoragePath C:\NCrunchCache -TestsToExecuteAutomatically "HasCategory 'HostHandoff'"
```

For a filtered run, NCrunch returns `TestsNotRun` (exit code `5`) because the other
specs were skipped. Check the selected result in `NCrunchResults\TestResultsInNUnitFormat.xml`.

The optional smoke test starts its own loopback server, checks isolation between
concurrent rooms, and plays a full one-round game through SignalR with real countdowns.
After a Debug build, use Node.js 24 and npm:

```powershell
npm ci --prefix .\src\Timtek.Fibbage.Web
npm run smoke --prefix .\src\Timtek.Fibbage.Web
```

### Load test a running server

`tests\Timtek.Fibbage.LoadTests` is a separate .NET 11 console test project. It
targets an already-running server; it does not start one or run automatically
with the unit specs. Each simulated player opens a room page and calls its
seat endpoint to obtain a cookie, then connects through SignalR over WebSockets,
joins, readies, and fetches its own `GameView` on state-change notifications. During every round it
submits a unique bluff and votes for an eligible answer, never its own bluff.
The server's real phase timers remain in effect.

Start the local server in one PowerShell terminal:

```powershell
dotnet run --project .\src\Timtek.Fibbage.Web
```

In a second terminal, start with a small concurrent-room check:

```powershell
dotnet run --project .\tests\Timtek.Fibbage.LoadTests -- `
    --rooms 2 --players 3 --rounds 2
```

For the full workload of 128 rooms, each with 24 players playing ten rounds:

```powershell
dotnet run --project .\tests\Timtek.Fibbage.LoadTests -- `
    --rooms 128 --players 24 --rounds 10
```

The default endpoint is `http://localhost:5080/`. To target an authorized LAN
host, add `--endpoint http://192.168.10.25:5080/` (replace the address). A base
URL with a path prefix is supported, and HTTPS certificate validation remains
enabled. The project never changes the target server's configuration.

Room creation is paced at least 3.1 seconds apart to respect the site's
20-per-minute limit. Every room is filled before any game starts, and every
connection is retained until all games finish, so the full run reaches 3,072
simultaneous seats. Preparation alone takes at least about 6.5 minutes at
128 rooms, followed by roughly seven minutes of gameplay when submissions
are prompt. Allow more time if the server is slow.

Use `--help` for all options. Defaults are one room, twelve players per room,
ten rounds, a 30-minute overall deadline (including preparation), and a
15-second per-operation timeout. `--room-interval-seconds` can slow the ramp,
`--duration-minutes` changes the deadline, and `--output` changes the results
directory.

`Ctrl+C`, the overall deadline, or the first room/player failure stops the
workload and disconnects all test seats. Validation errors, HTTP `429`/`503`,
unexpected disconnects, and missed round actions are failures, not automatic
retries or successful games. Exit codes are `0` for success, `1` for a failure,
`2` for invalid arguments, and `3` for cancellation/deadline expiry.

The console shows occupancy, completed rooms, operation failures, and
disconnects every five seconds. JSON and CSV reports go to the ignored
`LoadTestResults` directory by default, with unique filenames for each run.
They include the peak connection count, room identities and outcomes,
operation counts, latency mean/p50/p95/p99/maximum, and failure details.
Percentiles use the most recent 8,192 samples per operation; counts, means,
and maxima cover the full run. Reports do not include seat cookies or command
arguments.

Test rooms remain on the server until its normal 30-minute unoccupied-room
expiry; disconnecting does not delete them. Existing rooms also count toward
the 128-room capacity, and other creation traffic shares the rate limit.
Use an otherwise-empty experimental server for a full-capacity run. Watch the
operator dashboards and server logs, and monitor the load-generator machine
as well: either machine can become the bottleneck. For local dashboard access,
run the `LocalOperator` profile and target `http://127.0.0.1:5081/`.

The [design spec](docs/Fibbage/Fibbage%20Design%20Spec.md) describes the rules and MVP.
The server loads the 2,076-question General Trivia bank (`questions.json`) and the
themed packs from `src/Timtek.Fibbage.Web/Data/` at startup. Alternate answers record
equivalent spellings, names and phrasings for the primary correct answer.

## Deploy with Docker

Pushes to `main` build and check the container, then publish `ghcr.io/timtek-systems/timtek.fibbage`
for `linux/amd64` and `linux/arm64` with `latest` and the full commit SHA as tags.
To start it manually, open **Actions > Publish Fibbage container > Run workflow**
and select `main`. Other branches cannot publish.
After the first successful publish, make the GHCR package public in its package settings
so the VPS and Watchtower can pull it without credentials.

Put `deploy/docker-compose.yaml` in `~/docker/fibbage/` on the VPS, then run
`docker compose up -d` from that directory. The service listens on the VPS's
`127.0.0.1:5080` for private access or a local reverse proxy. For a public
deployment, keep the backend private and configure the proxy to terminate HTTPS,
preserve the public `Host`, forward `X-Forwarded-Proto`, and enable WebSocket
upgrades for SignalR. When the proxy reaches Fibbage over a Docker network, set
`ReverseProxy__KnownNetwork` on the Fibbage service to the trusted proxy network's
CIDR so generated invites use HTTPS and the browser seat cookie is marked secure.
For Nginx Proxy Manager on the `proxy` network, look up the subnet with
`docker network inspect proxy`. Trust only a network whose peers can set forwarding
headers on your behalf; local loopback proxies are already trusted.

To force invites and QR codes to use your public hostname, set
`Invitations:PublicOrigin` in `appsettings.json` or add this under the Fibbage
service in `docker-compose.yaml`:

```yaml
environment:
  Invitations__PublicOrigin: "https://fibbage.example.com"
```

Use the same hostname as the Nginx Proxy Manager Proxy Host. Include the public
scheme and, if nonstandard, port; omit the path. Apply Compose changes with
`docker compose up -d`. This setting changes generated invitations only: NPM
still forwards to `http://fibbage:5080`, and trusted forwarding still controls the
secure seat cookie. Leave it unset to keep automatic request/LAN address selection.

Use the existing Watchtower instance, with Fibbage included in any container or scope
filters. Watchtower pulls `latest` and replaces the container on its next scheduled
check, not immediately on push. The restart ends all in-memory games and invalidates
their room invites and scheduled starts, but the `question-history` named volume
preserves the question history. For an existing deployment, copy the updated Compose
file to the VPS and run `docker compose up -d` to attach the volume.

Outside Docker, the history is stored in `App_Data/question-history.json` under the
application's content root. To change its directory, set `QuestionHistory__Directory`
to a writable path. Run only one Fibbage server instance per history directory.

### Browser security headers

Enable HSTS at the HTTPS reverse proxy, not on the plain-HTTP LAN service.
Fibbage sets `X-Content-Type-Options`, `Referrer-Policy`, and `Permissions-Policy`
on its responses. Responses generated by the proxy itself, such as an operator
login challenge, are controlled by the proxy.

The app sends `Content-Security-Policy-Report-Only` without a remote report
collector. Before enforcing the policy, check the browser developer console on
the public HTTPS host while joining and playing a room, copying invites with QR
codes enabled, and opening the operator dashboard if configured. Check LAN play
too if you use it.

### Operator dashboard with Nginx Proxy Manager

`/admin/games` lists the current rooms, hosts, stages, rounds, online player counts,
and timers. Open a room to observe its current question, submitted bluffs, and
scores without taking a player seat. The observer can see bluffs before players
can, so do not share the observer screen with players.

From the room observer, choose **Open presentation view** for a dashboard you can
show to players. It follows the room live with standings, the current question
and a draining countdown bar. Player badges show when each person has entered a
bluff or voted, without showing the answer or vote. After voting closes it shows the true answer and
whether each player voted correctly, voted incorrectly, or did not vote. It
never displays bluff text. The presentation uses the same operator access as the
observer and falls back to periodic refresh if live updates are unavailable.

The **Question packs** page at `/admin/packs` (which does not auto-refresh) lists every pack and lets an
operator disable or enable it for all games. Each pack has a slider that reads
**Enabled** or **Disabled**; changes are applied together with the **Save** button, so the
page does not reload while you work down the list. Disabled packs, such as seasonal or
special-occasion packs, stay installed but are hidden from game hosts and cannot
be enabled. Rooms that had already selected a disabled pack stop drawing from it
the next time a game starts; games in progress are unaffected. At least one pack
must stay available. The setting is saved in `disabled-question-packs.json` in
the same directory as the question history, so it survives restarts.

`/admin/metrics` is a separate live dashboard with compact cards pairing current
readings with rolling charts for rooms, players, connections, process CPU, and
working set. The dashboard also shows configured room and connection limits, rooms
by phase, and process uptime. Samples are collected while the dashboard is open,
held in memory for up to 15 minutes, and not persisted.

The dashboard is off by default. To enable it with Nginx Proxy Manager (NPM)
2.16.0 or newer, use a current patched release and configure:

1. Generate a random shared key (for example, `openssl rand -hex 32`). Set it as
   `OperatorDashboard__ProxyKey` in the **Fibbage** container environment and
   recreate the container. Keep the key out of source control. It is separate
   from the operator username and password.
2. In NPM, create an **Access List** with an operator username and password under
   **Authorization**. Leave **Pass Auth to Host** disabled. On the Fibbage
   **Proxy Host**, leave the main access list **Publicly Accessible**, enable
   **Force SSL**, and keep WebSocket support enabled for players.
3. In **Custom Locations**, add `~* ^/admin(?:/|$)` with the same upstream scheme,
   host, and port as the public host (no path suffix). Select the operator Access
   List for that location and put this directive in that location's **Advanced**
   configuration, substituting the same shared key:

   ```nginx
   proxy_set_header X-Fibbage-Operator-Key "<64-character hex key>";
   ```

   Set the header **only** on the protected location. Avoid caching admin
   responses. NPM manages the credentials without any Docker volume edits.
4. Check that `/admin/games`, `/admin/metrics`, a room's observer and presentation
   URLs, and their `?handler=Snapshot` URLs return `401` through NPM without
   credentials; also check `/Admin/games`. Confirm the operator login works,
   the presentation updates as rounds advance, and regular room invites still
   open without credentials. A direct request without the proxy key returns
   `404`. Keep the Fibbage backend port off the public network.

## Development cost log

Estimated costs use $0.01 USD per AI Credit (AIC). The initial MVP cost about £1,
depending on the exchange rate.

| Date | Task or milestone | AIC used | Total AIC | Est. cost (USD) | Est. total (USD) |
| --- | --- | ---: | ---: | ---: | ---: |
| 2026-12-02 | Built the initial playable MVP with GPT-6.2 Sol. | 131.99 | 131.99 | $1.32 | $1.32 |
| 2026-12-02 | Added the repository cost-tracking instruction and running log. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Added the full GitFlow informational version to the shared web footer. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-08 | Added a separate operator metrics dashboard with live gauges and rolling charts. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Opened voting as soon as the last bluff is submitted and made round phases more distinct. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Added a player-facing rules guide to the landing page. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Enabled LAN play by default and added a copyable lobby invite link. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Added an introduction to the How to play guide. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Made voting answers display in consistent casing. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Added a scannable, copyable lobby invite QR code. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Added a copyable Teams invite with the join link and QR code. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Documented why isolated phone Wi-Fi cannot reach an office-LAN game and how to join from an office computer. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Added host-controlled scheduled starts and a lobby countdown. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Made the planned round count editable and visible to all players until the game starts. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Added four themed question packs and host controls to select packs before each game. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Made the lobby and Teams invite QR code opt-in through server configuration. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Split the scheduled-start round-count spec into independent assertions. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-05 | Made the game layout responsive, with scores alongside gameplay on wide screens. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-05 | Removed the redundant header label and moved the logo closer to the title. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-05 | Changed the web page title to Timtek Fibbage. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-05 | Added GHCR container publishing and a Watchtower-enabled Compose definition. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-05 | Enabled manual runs of the container publishing workflow on `main`. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-05 | Made the container smoke test tolerate startup resets and report failed container state. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-05 | Added independent invite-only game rooms with isolated SignalR traffic and room expiry. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-05 | Added a configurable public origin for invitations behind a reverse proxy. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-05 | Documented the published 0.2.3 and upcoming 0.3.0 releases. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-05 | Blocked alternate correct answers as bluffs and reviewed all five question packs for aliases. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-06 | Added question packs for The Simpsons, Futurama, and The Avengers. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-06 | Added an operator dashboard and read-only room observer protected by Nginx Proxy Manager. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-06 | Documented trusted office LAN use and reverse-proxy requirements for public deployment. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-06 | Listed the .NET 11 SDK as a prerequisite for running Fibbage locally. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-07 | Added cumulative voting-time tie breaks to the final leaderboard. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-07 | Added persistent question history across rooms, restarts, and question-pack changes. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-07 | Expanded General Trivia to 2,076 questions and supplied alternate answers for every entry. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-07 | Displayed the question count beside each pack name in the lobby. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-07 | Raised the per-room player limit from 12 to 24. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-08 | Added site-wide browser security headers and a report-only content security policy. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-08 | Redesigned operator metrics as a compact, responsive dashboard. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-08 | Added a loopback-only local launch profile for previewing operator dashboards. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-09 | Kept host ownership through refreshes with reconnect grace, acting hosts, explicit handoff, and host-event logging. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-08 | Added a configurable SignalR load-test project with paced room creation, full-game scenarios, cancellation, and JSON/CSV reports. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-09 | Added abstention penalties, input progress, and early reveal, and made truth and bluff results easier to distinguish. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-09 | Discouraged selecting and copying game questions in the browser. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-09 | Updated the game requirements for duplicate bluffs and correct-answer submissions ([#8](https://github.com/Timtek-Systems/Timtek.Fibbage/issues/8)). | Pending | 131.99 | Pending | $1.32 |
| 2026-12-09 | Implemented silent acceptance of duplicate and correct submissions, grouped voting options, and full points for each shared bluff author. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-09 | Integrated shared bluffs and correct-answer submissions with round progress, early reveal, and abstention penalties on `develop`. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-10 | Restored host control after disconnects and added automatic reconnection and private seat recovery. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-09 | Added an optional Astronomy question pack with 528 questions. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-10 | Resolved the host-handoff and seat-recovery merge conflict while retaining both feature sets. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-10 | Made lobby readiness more visible and left unready players out of games ([#11](https://github.com/Timtek-Systems/Timtek.Fibbage/issues/11)). | Pending | 131.99 | Pending | $1.32 |
| 2026-12-10 | Merged lobby readiness with seat recovery and invalidated recovery codes when unready seats are removed. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-10 | Removed generated NCrunch caches from version control and expanded artifact ignores. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-10 | Merged the NCrunch artifact cleanup into lobby readiness. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-11 | Ranked final score ties by correct votes before voting time, kept shared ranks for exact ties, and explained the rules in How to play. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-15 | Added Electronics, Ocean Signal, and Graphic Design question packs with 200 questions each. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-16 | Fixed smoke checks for the browser mock, host reconnect grace period, and new question packs. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-16 | Matched the room observer's bluff and vote checkmarks to the player screens. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-16 | Added a spoiler-free live room presentation with animated standings, a countdown gauge, and post-vote results. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-16 | Added live completion badges for bluff submissions and votes to the presentation leaderboard. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-16 | Added a PowerShell launcher for the local operator preview with hot reload. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-16 | Added draining countdown bars to timed player screens and scheduled starts ([#15](https://github.com/Timtek-Systems/Timtek.Fibbage/issues/15)). | Pending | 131.99 | Pending | $1.32 |
| 2026-12-17 | Added a Christmas Edition question pack with 281 questions and alternate answers. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-21 | Let operators disable or enable question packs globally from the game dashboard ([#19](https://github.com/Timtek-Systems/Timtek.Fibbage/issues/19)). | Pending | 131.99 | Pending | $1.32 |
| 2026-12-21 | Replaced per-pack enable/disable buttons with Enabled/Disabled slider toggles and a single Save button so the page no longer reloads to the top. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-22 | Removed the separate question preview so bluff entry and the 30-second countdown start as soon as each question appears ([#18](https://github.com/Timtek-Systems/Timtek.Fibbage/issues/18)). | Pending | 131.99 | Pending | $1.32 |
