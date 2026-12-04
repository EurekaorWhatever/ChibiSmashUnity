# 🌐 Network Engineering Summary: Chibi Clash

🎮 Unity 6000.6.7f1 · 📡 protocol 6 · 📜 rules v27 · 👥 2-4 players online · 📅 2026-12-02

🔗 Linked to Unity Gaming Services (Relay, Lobby and Friends turned on; Relay region tested: Singapore)

## 💡 The idea

Chibi Clash uses **rollback netcode**. Many modern fighting games use it too.

- 🚫🖥️ **No game server.** Both players' computers run the same game.
- 🎮 **Only button presses are sent.** About 11 bytes, 60 times per second.
- 🔮 **Guess, then fix.** If the other player's input is late, the game guesses it. If the guess was wrong, the game
  goes back a few frames and fixes it before you see anything.
- ⚡ **Your controls always feel instant**, even with lag.

## 🏗️ How it connects

```
🧑 Player A ──► 🖥️ game ──► 📶 internet ──► ☁️ Unity Relay ◄── 📶 internet ◄── 🖥️ game ◄── 🧑 Player B
```

⭐ **3-4 players use a star.** Every guest connects to the host's game (one Relay code for everyone). The host's game
passes each player's button presses on to the others. It is only a messenger: it never decides anything, every game
still runs the full match itself.

```
🧑 Guest 1 ─┐
🧑 Guest 2 ─┼──► ☁️ Relay ──► 🖥️ host game (passes inputs on) ──► ☁️ Relay ──► every other player
🧑 Guest 3 ─┘
```

| Part | What it does |
|---|---|
| 🔑 Unity Authentication | Signs the player in |
| 🚪 Unity Lobby | Rooms and matchmaking (no gameplay) |
| ☁️ Unity Relay | Passes messages between players and hides their IP addresses |
| 📦 Unity Transport | Sends fast messages: UDP on PC, secure WebSockets (wss) in the browser |
| ⏪ `ChibiRollbackSession` | Guesses, goes back and fixes, checks both games match |
| 🧠 `ChibiSimulation` | The game rules |

## 🔢 Key numbers

| Setting | Value |
|---|---|
| ⏱️ Game speed | 60 ticks per second |
| 🎮 Input size | 16 bits per player per tick |
| ⏳ Input delay | 2 frames (1v1) · 3 frames (3-4 players) |
| ⏪ Most frames it can go back | 8 (1v1) · 10 (3-4 players) |
| 🔁 Inputs sent again in each message | up to 16 per player (fixes lost messages) |
| ✅ "Do all games match?" check | every 30 frames, every game against every other |
| 📦 Biggest input message | 216 bytes (256 for any message) |
| 📶 Host upload with 4 players | about 23 KB/s (190 kbit/s) |

## 🎯 Same result on both computers

Rollback only works if both computers get **exactly** the same result. So the game was rebuilt:

- 🔢 **Whole numbers only:** no decimals, no Unity physics.
- 🎲 **Its own dice:** a random number generator saved inside the match.
- 💾 **One save box:** the whole match is in one place, so it is easy to save, load and compare.
- 👀 **Visuals only watch:** animations, effects and the HUD read the game but never change it.

## 🕹️ Game modes

| Mode | How you connect |
|---|---|
| 🏠 Matchmaking (rooms) | PLAY → MATCHMAKING. Make a private room (2-4 players) and share its code. 👥 The fight starts when everyone in the room (2, 3 or 4 players) pressed OK. 3-4 players = 👑 Battle Royale. |
| 📨 Invite by name | In your room, type a player's in-game name. A box drops down from the **top of their screen** on any page or window, and in offline fights, for 60 seconds: ✅ **ACCEPT** joins the room, ❌ **DECLINE** closes it. Nothing pops up during an online match (leaving it would be a loss). 🛡️ The buttons wake up after 0.8 s, and in a running fight ACCEPT first pauses and asks SURE?, so an attack click can never accept by accident. The game looks for invites every 5-6 s on the rooms pages and every 10-11 s elsewhere. |
| 👥 Friends | **FRIENDS** button (top right). Add a player by friend name (`Kira#48210`, shown with COPY), or press **+ FRIEND** on their seat in a room. A friend request drops down from the top too: ACCEPT, DECLINE or LATER. The list shows who is online. The friends list has no invite button: rooms invite by name. |
| ⚡ Quick match | Vs Online → Solo. 👑 Battle Royale for up to 4. Finds the closest players first (your country → region → world). Starts at once with 4, or with 2-3 after 20 seconds. |
| 🏢 LAN | Same Wi-Fi or network, no internet needed (PC version only) |
| 🤖 Vs CPU / Training | Offline, the same game rules. Vs CPU: easy, medium or hard. |

🤝 Before each online match, both games check they are the same version. Different versions are not allowed to
play together.

🆕 Rules v26 (2026-11-26): 📷 with a full meter, holding your character's pose for 0.5 s fires the ultimate (the Ult key still works). The camera is for the ultimate only: poses no longer block, super jump or throw a fireball. A v25 game and a v26 game refuse each other.

🆕 Rules v25 (2026-11-23): the game rules now know 3-4 fighters (👑 Battle Royale and 👥 2v2, no friendly fire in 2v2).
A player who leaves is out at an exact frame and the match goes on. A v24 game and a v25 game refuse each other.

🆕 Protocol 6 (2026-11-23): online for 2-4 players. Messages now say which player they belong to, and a new "Roster"
message shares every player's name. A protocol 5 game and a protocol 6 game refuse each other.

## 🏆 Match results

| What happens | Result |
|---|---|
| 💥 KO or time runs out | Win / lose / draw (both KO at the same moment = draw) |
| 🚪 Other player quits or disconnects (1v1) | You win |
| 🚪 A guest quits or disconnects (3-4 players) | That player is out (a loss for them), the match goes on |
| 🧮 One guest's game disagrees, or a guest claims "games disagree" (3-4 players) | That guest is out, the match goes on |
| 🏠 The host quits (3-4 players) | No contest for everyone |
| ⚠️ Games stop matching, or very bad lag | No contest |

## ⚠️ Limits

- 👮 **No server means no referee.** A player can force a "no contest". The host picks the random seed.
- ⭐ **In 3-4 player games the host passes everyone's inputs on.** A modified host could change a guest's button
  presses and also fake the matching checks, so nobody would notice. 👍 We accept this risk for now (no game server).
  The host can already end any match by leaving, and this needs a hacked game.
- 🧮 **Only the host compares every game (3-4 players).** If just one guest's game disagrees, that guest is out and the
  match goes on. If the host's own game disagrees, it is a no contest.
  🙈 A guest that sends no check, or copies the host's, can hide only its own wrong game. If the check is waiting for
  a player who leaves, it is decided without them.
- 🪑 **Room seats are locked to players.** Each player shows a secret code's fingerprint in the room. Only the player
  with that seat's secret can take it in the fight, and the secret is new for every fight. Room fights show each
  player's room name.
- 📶 **Guest to guest goes through the host**, so it has one extra hop of lag.
- 🏷️ **Names are unique when claimed through the game.** A small server script (Cloud Code "ChibiNames") keeps one
  list of every name and counts players and daily launches. A name someone else has shows "This name is already
  taken". 📴 Offline, the name is saved on your computer and claimed before you play online. Details:
  `docs/architecture/netcode/player-names.md`.
- 🎭 **Names in rooms, invites and the match handshake are still self-reported.** A modified game can skip the claim
  and show any name. Invites still show who sent them, nothing joins by itself, and at most 3 invites wait at once.
- ⏳ **Names never expire**, even when a player stops playing.
- 🌍 **Web version** (GitHub Pages link): online play goes through Relay with secure WebSockets. LAN is not possible
  in a browser. 🤝 Web and PC players can play each other (Unity supports this cross-play).
  ⏱️ The browser has no extra threads, so online waits use Unity's `Awaitable.WaitForSecondsAsync`, never
  `Task.Delay` (a .NET timer that may never fire on the web).

## 📈 How many players can play?

💡 **Short answer: as many as Unity's services and the web host allow.** Nothing is truly unlimited, but nothing in
the game itself gets slower when more people play.

- 🚫🖥️ **No game server.** Each match runs on the players' own devices. A new match adds no load to any server of
  ours, because we have none. Relay only passes the small input messages on.
- 🚪 **Lobby limits are per player**, so they do not shrink when more people play. Each player may, for example,
  search 1 time per second, create 20 lobbies per minute and update a lobby 60 times per minute. Our game stays well
  under these (one search every 6-8 s, one room read every 2 s). Lobby searches are filtered by Unity's server, so a
  search costs the same with 10 players or 1 million.
- ☁️ **Relay:** 60 allocations, 60 join codes and 60 joins per minute per player. Up to 150 players per host (we use 4).
  How many matches a region holds at once is **not published**: it is set by Unity's capacity and plan.
- 🏷️ **Cloud Code (names):** 600 calls per minute per player (we use about 2 per launch). Scripts run for at most 15 s.
- 💳 **Total traffic for the whole game** (all players together) is **set by Unity's plan** (free tier, then pay as you
  go). Unity publishes no fixed top number.
- 🗂️ **The one thing that grows with ALL players:** the name list. It is split into 256 parts. If each part holds
  2,000 names (the limit our script assumes), the list is full at about 500,000 players. A bigger list needs a server
  script update (planned in `docs/architecture/netcode/scale-audit-2026-11-29.md`).
- 🌍 **GitHub Pages:** about **100 GB per month** (a soft limit) and 1 GB per site. Each new visitor downloads the game
  once. Repeat visits use the browser cache, so they cost almost nothing (a short "nothing changed" check). Past the
  limit, GitHub may ask us to use a CDN or another host.

🛟 **When a service is busy:**

- ⏳ Quick match shows **"Servers are busy. Retrying in N s..."** and tries again by itself (up to 6 times, about
  3-4 minutes), then says **"Servers are busy right now"**. SEARCH AGAIN starts over. CANCEL works at any moment.
- 📈 Every "too many requests" answer makes the game wait **longer each time** (5-10 s, then 10-20 s, up to 1-2 min),
  with a **random part**, so thousands of players never all come back in the same second.
- 🎲 Room screens read the room every 2 s **± 15 %**, so players do not all ask at once.
- ⏱️ Signing in gives up after **20 seconds** with a clear message, so no screen waits forever.

## ⚡ Faster loading (2026-11-29)

- 🖼️ **Instant loading page:** the web page shows the Chibi Clash loading screen at once, before the game finishes
  downloading.
- 📝 **HTML first screens:** age and language are asked on simple web screens while the game downloads.
- 📦 **Content packs on demand:** fighters' and stages' art download in the background, starting while the game engine
  is still starting up (2026-12-04). The first fight's art (sounds, the first stage, the fighters) comes first.
- 🚦 **At most 3 downloads at once** (2026-12-04), and the newest request goes first, so the fighters a player just
  picked arrive before anything else instead of sharing weak Wi-Fi with every other pack.
- 🤝 **Online waits for all packs.** Quick match, rooms and invites start only when every fighter and stage is
  downloaded, so every device has exactly the same files before a match. The search screen opens at once and the
  wait happens behind it.

## 🧈 Smooth group matches (2026-12-04)

- 👥 **All 3-4 fighters load before the fight.** Before, only 2 fighters' art loaded early, so in a 3-4 player match the
  others loaded in the middle of the fight. That froze the game for a moment and made rollback catch up (lag).
- ⏪ **Rollback corrections glide.** When a late input moves a fighter, the fighter slides to the right place over
  about 0.1 s instead of jumping. Only the drawing changes: the game result is the same on every computer.

## ✅ Testing

🧪 Automatic tests check the game and network code: **2,163 passing** at the last full run (2026-12-04). GitHub runs
them on every push too.

- 🔐 known-result tests
- ⏪ rollback tests
- 📶 real network tests
- 🎬 replay tests

👀 Network and security reviewers checked the changes.

📚 More details: `docs/architecture/netcode/`
