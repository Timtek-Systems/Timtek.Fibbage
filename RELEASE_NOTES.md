# Fibbage release notes

## 0.3.1

- Added three optional question packs with at least 100 questions each: The Simpsons, Futurama, and The Avengers (the four MCU Avengers films).
- Listed alternate correct answers, such as Jessica for Lady Jessica, are no longer accepted as bluffs. Voting still shows a single correct choice.

## 0.3.0

**Multiple games can run at the same time.** The home page now lets you **Create game** or **Join game** with a room code. Players can also open an invitation link directly. Each room supports 3–12 players and has its own roster, host, question packs, schedule, and scores. Share the invite only with your group: anyone with the link or code can join an open lobby.

- **Play again with this group** returns the connected players to the same lobby after a game. **Create game** starts a fresh lobby with a new invite. Reopen the same link in the same browser profile to reconnect to your seat.
- Empty rooms expire after 30 minutes, or 30 minutes after their scheduled start if one is pending. The server holds up to 128 rooms and limits room creation to 20 requests per minute across the site.
- Behind an HTTPS reverse proxy, set `Invitations__PublicOrigin` to the public origin (for example, `https://fibbage.example.com`) so copied links, Teams invites, and optional QR codes use the correct hostname. See the [reverse-proxy setup in the README](README.md#deploy-with-docker).

**Upgrade note:** The site root is now a game picker, not a shared lobby. Create a room and share its new link. Rooms are held in memory, so a container restart, including a Watchtower update, ends all active games and invalidates their invites and scheduled starts.

## 0.2.3

**First public web deployment.** Fibbage runs in a browser for 3–12 players, with one shared lobby per server. Players write bluffs, vote for the truth, and see round results and a final leaderboard.

- The host can start immediately or schedule a start. The lobby shows a countdown and stays open if fewer than three players are connected when the timer expires. Everyone can see the planned round count and selected question packs before play.
- General Trivia is enabled by default. Hosts can mix it with four themed packs: Harry Potter, Dune, Star Wars, and Star Trek. Each themed pack has 100 questions, and a game does not repeat prompts.
- Voting opens as soon as everyone submits a bluff or the writing timer expires. Clearer phase styling, consistent answer casing, and a responsive layout make the game easier to follow.
- The lobby provides a copyable join link and a formatted Teams invitation. QR codes are optional and off by default. A **How to play** guide explains scoring and round flow.
- GitHub Actions builds and smoke-checks the Docker image on pushes to `main` or on manual runs from `main`. It publishes Linux `amd64` and `arm64` images to GHCR with `latest` and commit-SHA tags. The VPS uses Docker Compose and Watchtower to pick up updates.
