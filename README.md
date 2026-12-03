# LAN Fibbage

A Timtek Systems lunchtime bluffing game for 3–12 players on the same local network.

## Run locally

Install the .NET 11 SDK. From the repository root in PowerShell:

```powershell
dotnet run --project .\src\Timtek.Fibbage.Web
```

The build downloads and verifies the pinned SignalR browser client when needed. A fresh
checkout needs internet access to restore dependencies, but building and running the game
do not require Node.js or npm.

Open `http://localhost:5080` and join the lobby. Players on the same network can
scan the lobby QR code with their phone camera. Use **Copy for Teams** to paste a
ready-to-send invite with the link and QR code. You can also use **Copy join link**
or **Copy QR code** separately. If your messaging app drops the image, paste the QR
code separately using the browser's **Copy image** command, or use **Copy QR code**
from the lobby on `localhost` to copy the image directly.

The game listens for LAN connections by default. Run it only on a trusted
network; if another device can't open the link, check whether the network or
firewall blocks inbound TCP port `5080`. For local-only play, add
`-- --urls http://localhost:5080` to the launch command. The game does not need
internet access after dependencies are installed.

The first player to join is host. Once at least three players are connected, the
host picks a round count and starts the game. Use separate browser profiles to try
multiple seats locally; tabs in the same profile share a seat. Keep using the same
address and browser profile to reconnect. Restarting the process ends the game.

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

The optional smoke test starts its own loopback server and plays a full one-round game
through SignalR, with the real countdowns. After a Debug build, use Node.js 24 and npm:

```powershell
npm ci --prefix .\src\Timtek.Fibbage.Web
npm run smoke --prefix .\src\Timtek.Fibbage.Web
```

The [design spec](docs/Fibbage/Fibbage%20Design%20Spec.md) describes the rules and MVP.
The host loads its default question bank from `src/Timtek.Fibbage.Web/Data/questions.json`.

## Development cost log

Estimated costs use $0.01 USD per AI Credit (AIC). The initial MVP cost about £1,
depending on the exchange rate.

| Date | Task or milestone | AIC used | Total AIC | Est. cost (USD) | Est. total (USD) |
| --- | --- | ---: | ---: | ---: | ---: |
| 2026-12-02 | Built the initial playable MVP with GPT-6.2 Sol. | 131.99 | 131.99 | $1.32 | $1.32 |
| 2026-12-02 | Added the repository cost-tracking instruction and running log. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Added the full GitFlow informational version to the shared web footer. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Opened voting as soon as the last bluff is submitted and made round phases more distinct. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Added a player-facing rules guide to the landing page. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Enabled LAN play by default and added a copyable lobby invite link. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Added an introduction to the How to play guide. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Made voting answers display in consistent casing. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Added a scannable, copyable lobby invite QR code. | Pending | 131.99 | Pending | $1.32 |
| 2026-12-03 | Added a copyable Teams invite with the join link and QR code. | Pending | 131.99 | Pending | $1.32 |
