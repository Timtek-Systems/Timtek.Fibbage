# LAN Fibbage

A Timtek Systems lunchtime bluffing game for 3–12 players on the same local network.

## Run locally

Install the .NET 11 SDK and Node.js 24 with npm. From the repository root in PowerShell:

```powershell
npm ci --prefix .\src\Timtek.Fibbage.Web
dotnet run --project .\src\Timtek.Fibbage.Web\Timtek.Fibbage.Web.csproj -- --urls http://localhost:5080
```

Open `http://localhost:5080`. To play on other devices, use `http://0.0.0.0:5080` as the
`--urls` value and share `http://<host-LAN-address>:5080` with players. Keep the port
on the trusted office network and follow office IT policy for inbound access. The
game does not need internet access after dependencies are installed.

The first player to join is host. Once at least three players are connected, the
host picks a round count and starts the game. Use separate browser profiles to try
multiple seats locally; tabs in the same profile share a seat. Keep using the same
address and browser profile to reconnect. Restarting the process ends the game.

## Build and verify

```powershell
dotnet build
& 'C:\NCrunch Console Tool\NCrunch.exe' Timtek.Fibbage.slnx /O NCrunchResults -NCrunchCacheStoragePath C:\NCrunchCache
npm run smoke --prefix .\src\Timtek.Fibbage.Web
```

For just the host-handoff spec:

```powershell
& 'C:\NCrunch Console Tool\NCrunch.exe' Timtek.Fibbage.slnx /O NCrunchResults -NCrunchCacheStoragePath C:\NCrunchCache -TestsToExecuteAutomatically "HasCategory 'HostHandoff'"
```

For a filtered run, NCrunch returns `TestsNotRun` (exit code `5`) because the other
specs were skipped. Check the selected result in `NCrunchResults\TestResultsInNUnitFormat.xml`.

The smoke test starts its own loopback server and plays a full one-round game
through SignalR, with the real countdowns. Run it after a Debug build and `npm ci`.

The [design spec](docs/Fibbage/Fibbage%20Design%20Spec.md) describes the rules and MVP.
The host loads its default question bank from `src/Timtek.Fibbage.Web/Data/questions.json`.

## Development cost log

Estimated costs use $0.01 USD per AI Credit (AIC). The initial MVP cost about £1,
depending on the exchange rate.

| Date | Task or milestone | AIC used | Total AIC | Est. cost (USD) | Est. total (USD) |
| --- | --- | ---: | ---: | ---: | ---: |
| 2026-12-02 | Built the initial playable MVP with GPT-6.2 Sol. | 131.99 | 131.99 | $1.32 | $1.32 |
| 2026-12-02 | Added the repository cost-tracking instruction and running log. | Pending | 131.99 | Pending | $1.32 |
