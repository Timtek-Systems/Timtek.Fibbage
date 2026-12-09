# Copilot instructions for Timtek.Fibbage

Use the [Fibbage Design Spec](../docs/Fibbage/Fibbage%20Design%20Spec.md) for product requirements and the [README](../README.md) for LAN setup.

## Build and test

- Run `dotnet build` with the .NET 11 SDK. The web project restores the pinned SignalR browser client during the build without Node.js.
- Run the unit suite with `& 'C:\NCrunch Console Tool\NCrunch.exe' Timtek.Fibbage.slnx /O NCrunchResults -NCrunchCacheStoragePath C:\NCrunchCache`. Append `-TestsToExecuteAutomatically "HasCategory 'HostHandoff'"` to run a single spec.
- For the optional smoke test, run `npm ci --prefix .\src\Timtek.Fibbage.Web` and then `npm run smoke --prefix .\src\Timtek.Fibbage.Web` after a Debug build. It starts its own loopback server and exercises a full round through SignalR.

## Architecture

- LAN Fibbage is a browser-based bluffing game for 3–24 players on the same local network. Players join by display name from phones, tablets, or PCs; the lobby shows connected players, readiness, and the current host.
- `Timtek.Fibbage.Game` owns game state, lobby management, question selection, round progression, validation and scoring. Keep this project independent of ASP.NET Core, SignalR and the UI. Use `TimeProvider` and a supplied question bank to exercise deadlines and scoring in-process.
- `Timtek.Fibbage.Web` hosts a single in-memory `GameRoom`, serializes state changes, and tracks SignalR connections by browser seat. SignalR sends invalidation notifications; Razor Pages and browser JavaScript fetch and render the per-browser `GameView`. Keep `GameState` and seat credentials out of SignalR payloads, and keep game rules out of the UI.
- The game moves from lobby to repeated question, bluff submission, voting, and score reveal phases, then to a final leaderboard. The MVP covers that complete flow and a question bank of 50–100 questions.

## Gameplay conventions

- Keep submissions hidden during the 30-second writing phase. Accept duplicate bluffs and submissions matching the primary correct answer or a listed alternate without revealing whether a submission was unique, duplicated, or correct. Compare ignoring case and surrounding whitespace.
- For voting, shuffle the primary correct answer with one option per distinct bluff. Never show a correct variant as a separate option or reveal which answer is correct or who wrote each bluff before voting closes. Players cannot vote for a bluff they authored or co-authored and may abstain when the 20-second timer expires. The server then reveals the truth, player choices, and points.
- Award 1,000 points for voting correctly and the full 500 points to each author of a bluff per opponent fooled. Players who submitted any correct answer cannot earn bluff-author points that round. Fast-vote and streak bonuses are optional, not part of baseline scoring. The final leaderboard shows total score, correct answers, players fooled, and best bluff.
- The target experience is twelve colleagues joining on phones and finishing ten rounds in under fifteen minutes. Custom office question packs are a design goal; a pack editor and JSON import/export are optional expansions.

## Development cost tracking

- At the end of each completed task or milestone, append a row to the [development cost log](../README.md#development-cost-log). Briefly describe what changed and record the AI Credits (AIC) used, the running AIC total, and the estimated cost for both the entry and the running total.
- Estimate costs at USD $0.01 per AIC unless the rate changes. Calculate the running cost from the unrounded credit total before rounding to cents. If usage is unavailable, mark the entry as pending and keep the last confirmed totals until it can be reconciled. Count each credit only once, including when a milestone wraps up tasks already logged.
