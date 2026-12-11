# LAN Fibbage
## Game Design Specification v0.1

### Overview

LAN Fibbage is a browser-based multiplayer bluffing game for 3-24 players on a local network.

Players are presented with unusual questions whose answers they are unlikely to
know. Each player tries to submit a believable fake answer. The primary correct
answer is mixed with one option per distinct bluff, and players attempt to
identify the real one.

Players score points by:

- Choosing the correct answer
- Fooling other players into selecting their fake answer
- Surviving multiple rounds and accumulating the highest score

The game is intended for office environments, team events, lunch breaks and social gatherings.

---

# Design Goals

## Primary Goals

- Learnable in under 60 seconds
- Supports up to 24 players
- Works on phones, tablets and PCs
- Requires no gaming skill
- Generates conversation and laughter
- Typical session length 10–30 minutes

## Secondary Goals

- Simple LAN deployment
- Minimal bandwidth
- Browser-based clients
- Easy addition of custom question packs

---

# Core Gameplay Loop

1. Question is presented
2. Players invent fake answers
3. Server collects responses
4. The primary correct answer and one option per distinct bluff are shuffled
5. Players vote on the answer they believe is correct
6. Scores are awarded
7. Results are shown
8. Next question begins

---

# Player Flow

## Joining

Player opens:

```
http://gameserver
```

Enters:

- Display name

Optional:

- Avatar colour
- Emoji icon

Lobby displays:

- Connected players
- Ready status
- Current host
- Planned round count
- Scheduled start time and countdown, when set

Players use **Mark ready** at the top of the lobby to take part. The lobby highlights
this action for unready players in the final minute before a scheduled start.
The host can start manually with at least three connected, ready players, or schedule
a future start. The host can change the round count until the game starts, without
moving the scheduled start time. The host can also change or cancel the schedule.
At the scheduled time, the game starts if at least three connected players are ready;
otherwise, the schedule expires and the lobby stays open. On a successful start, any
unready players are removed from the roster.

---

## Round Start

Question displayed:

> What animal was briefly employed as a station master in Japan?

Players have up to 30 seconds to submit a fake answer.

---

## Answer Submission Phase

Player enters:

> A red panda

or

> A trained ferret

or

> A capybara

Accept every response that meets the normal submission rules, including duplicate
bluffs and responses matching the primary correct answer or a listed alternate
correct answer. Acknowledge accepted submissions in the same way: do not tell
the submitting player whether the response was unique, duplicated, or correct.
Responses remain hidden during this phase.

The countdown stays visible until everyone has submitted or time runs out,
whichever comes first. The scores panel shows a check mark next to each player
who has submitted. Voting then opens immediately.

---

## Voting Options

The server shows the primary correct answer alongside one voting option per
distinct bluff. A submission matching the primary correct answer or a listed
alternate does not create a bluff option.
The primary correct answer is always shown, even if a player submitted an
alternate. If multiple players submit the same bluff, they are all authors of
the same option.

Example list (the primary correct answer is "A cat"):

- A cat
- A trained ferret
- A red panda
- A capybara
- A badger
- A goat
- A fox

Answers are shuffled without identifying the correct answer or the bluff authors.

---

## Voting Phase

Players select one answer.

Restrictions:

- Cannot vote for a bluff they authored or co-authored
- Can vote for the primary correct answer even if they submitted it or an alternate
- Can abstain if time expires

Players have up to 20 seconds to vote. The scores panel shows a check mark next
to each player who has voted, without showing their choice. The round reveals
as soon as everyone has voted or the timer runs out.

---

## Scoring Phase

Reveal:

### Correct Answer

✅ A cat

### Player Choices

| Player | Picked |
|----------|----------|
| Sarah | A red panda |
| Dave | A trained ferret |
| Tim | A cat |

### Points

| Player | Score |
|----------|----------|
| Tim | +1000 |
| Sarah | +0 |
| Dave | +0 |
| Bob | +500 (fooled Sarah) |
| Jane | +500 (fooled Dave) |

---

# Scoring System

## Correct Answer

1000 points for voting for the primary correct answer. Submitting a correct
response does not itself award points.

---

## Fooling Another Player

Each author receives the full 500 points per opponent who votes for their bluff.
If a bluff has multiple authors, the points are not split. A player who
submitted the primary correct answer or a listed alternate cannot earn any
bluff-author points that round.

Example:

A bluff with two authors is selected by 4 opponents. Each author earns:

```
4 × 500 = 2000 points
```

## Abstention

Deduct 500 points for missing the bluff deadline and 500 points for missing the
voting deadline. Both penalties apply if a player misses both.

---

## Final Leaderboard Tie Break

Rank players by highest total points, then by most correct votes, then by shortest cumulative voting time. Measure each round from when voting opens on the server to the player's first valid vote, in whole milliseconds. If the player does not vote before the deadline, count the entire 20-second window, even if they disconnect.

Players equal on all three share a rank and are marked `Tied`. The next distinct rank skips the places occupied by the tied players (for example, `1, 2, 2, 4`). Below a score, explain why a player placed below the previous distinct rank with the same score. Show only the deciding criterion, and display voting times to three decimal places only when they decided the placement.

---

## Fast Vote Bonus (Optional)

Correct answer selected with 10+ seconds remaining:

+250

Purpose:

- Prevent slow rounds
- Encourage decisions

---

## Streak Bonus (Optional)

3 correct answers in a row:

+500

---

# Question Categories

## Weird History

Examples:

- Which emperor allegedly declared war on rats?
- What was the shortest war in history?

---

## Science

Examples:

- What is a group of flamingos called?
- Which planet experiences diamond rain?

---

## Technology

Examples:

- What was the first webcam used to monitor?

(Coffee pot)

---

## Local Office Pack

Custom questions specific to the company.

Examples:

- Which meeting room was once a storage cupboard?
- Who consumed 17 doughnuts during the QA release party?

These tend to generate the most laughter.

---

## Absurd Facts

Examples:

- What colour are polar bear skins?
- Which country imports live reindeer to control golf courses?

---

# Round Structure

For a 12-player game:

| Stage | Time |
|---------|---------|
| Question display | 5s |
| Write answer | 30s |
| Voting | 20s |
| Reveal | 10s |
| Between rounds | 5s |

Total:

Approx. 70 seconds per round.

10 rounds:

Approx. 12 minutes.

---

# End Game

After selected number of rounds:

Display:

## Final Ranking

🥇 1st
🥈 2nd
🥉 3rd

Show:

- Total score
- Correct answers
- Players fooled
- Best bluff

---

# Technical Architecture

## Server

ASP.NET Core on .NET 11, hosted as one process on the office LAN. Players join by link
and display name without accounts, subject to office IT policy. The MVP keeps one game
in memory; a process restart ends it.

Responsibilities:

- Host game state
- Manage lobby
- Select questions
- Score rounds
- Broadcast updates

The first player owns host. The server advances all timed phases.
A disconnected owner retains host controls for a 60-second reconnection grace period.
If the owner does not return, the earliest connected player becomes acting host. The
owner automatically reclaims host controls when their browser reconnects. Host ownership
can also be explicitly transferred to a connected player or relinquished to the next
connected player. Record host events with their reason.
If the current host is removed at the start, the earliest remaining connected player
becomes host. If the owner is removed, ownership transfers to the host who remains
or takes over.

Active game seats are retained through disconnects. Before a game, an offline seat can be
reused if the lobby fills up, but the host owner's seat remains reserved. After the
leaderboard the host can return connected players and the reserved host owner to a fresh
lobby.

The C# game engine owns timers, phase transitions, submission/vote validation, scoring,
and what each player is allowed to see. It has no dependency on ASP.NET Core, SignalR,
or the browser; its clock and question bank can be controlled in unit specs.

---

## Client

Browser-based

Works on:

- Mobile
- Desktop
- Tablet

Razor Pages and browser JavaScript render player-specific views and send actions.
The browser countdown is informational; only the server accepts submissions and
advances phases. A browser can refresh, sleep, or close and reopen the same room
link without losing its seat while the room and seat still exist. If the
original host disconnects, a connected player acts as host until the original
host returns. Players can save a private, room-specific recovery code to reclaim
their seat if their browser cookie is lost.
seat or host ownership. If the original host disconnects, a connected player
acts as host until the original host returns. Players can save a private,
room-specific recovery code to reclaim their seat if their browser cookie is lost.

The start page displays the Timtek Systems name and logo using the company style
guide's Segoe UI typography and blue-to-purple palette.

---

## Networking

SignalR

SignalR pushes a notification when state changes, and each browser fetches its own
view over the hub. No polling required. SignalR payloads contain neither the private
room state nor browser credentials; the browser seat is identified by an HTTP-only
cookie.

---

# Data Model

- Each question pack stores category, prompt, primary correct answer, explanation,
  and any listed alternate correct answers for each question. The host can enable
  or disable packs in the lobby, keeping at least one enabled. At the start of each
  round, the server draws from the enabled packs and excludes prompts already shown
  in that game. It picks randomly from unseen prompts or reuses the least recently
  shown eligible prompt if none are unseen.
- One question history is shared by all rooms and saved before each prompt is shown.
  It survives server restarts and identifies prompts by their text, ignoring case and
  surrounding whitespace. Only the installed, enabled packs supply questions, so a
  removed prompt can't be drawn while it is absent and a rewritten prompt counts as new.
- A player seat has a public ID and display name, a private browser credential,
  connection and readiness status, and cumulative scoring statistics.
- A round holds the question, submissions, voting options, votes, and awarded
  points. Each voting option has an opaque ID, and a bluff option retains all
  its authors. Only after voting closes does the player view include the ID of
  the correct answer, bluff authors, votes, and round points.

---

# Anti-Cheat Measures

## Prevent Google

Answer phase limited to 30 seconds.

Questions chosen specifically because:

- Hard to search quickly
- Multiple believable answers exist

---

## Compare Submitted Answers

Ignore capitalization and surrounding whitespace when grouping duplicate bluffs
or comparing submissions against `correctAnswer` and `alternateAnswers`.
Question packs may list `alternateAnswers` for spellings, shorter names, or other
valid answers that the prompt allows. The game does not infer equivalence from
a partial match.

---

## Prevent Offensive Content

The MVP enforces display-name and bluff length limits and rejects control characters.
Profanity and slur filtering and host moderation can be added separately.

---

# Optional Expansion Features

## AI Question Generator

Generate additional questions dynamically.

---

## Team Mode

Department versus department.

Examples:

- Engineering vs QA
- Finance vs Sales

---

## Mystery Bonus Round

Every fake answer scores double.

---

## Audience Mode

Additional spectators can:

- Vote
- Predict winners
- Influence rounds

---

## Corporate Pack Editor

Create custom in-office question packs.

Export/import JSON files.

---

# MVP Scope

The minimum viable product should include:

- Lobby
- Up to 24 players
- Question database
- Answer submission
- Voting
- Scoring
- Leaderboard
- 50-100 questions

Everything else is optional.

Success criterion:

> A group of twelve colleagues can join using their phones, complete ten rounds in under fifteen minutes, and spend most of the session accusing each other of writing the stupid answer they just fell for.

## Acceptance Coverage

Focused MSpec specs and the browser smoke test must verify that duplicate bluffs
and correct-answer variants get the same submission confirmation as other
responses. They must also verify the resulting voting options and scoring for
duplicate authors and players who submitted a correct answer.