# Scale audit: online services and netcode (2026-11-29)

Request (user, 2026-11-29): smooth connections, "no clash at all", "unlimited devices".
Nothing is literally unlimited. This audit lists every player-count-dependent part, the real published limits,
and what the game does when it reaches them. Read-only audit first; the fixes are listed in "Fix log" at the end.

Scope: `Assets/ChibiClash/Scripts/Netcode/` (NetworkRoomManager, ChibiRoomService, ChibiNameInvites,
ChibiNameRegistry, ChibiSocialManager, ChibiAccount, ChibiP2PPeerLoop, ChibiUtpTransport),
`Assets/ChibiClash/Scripts/Game/GameManager.Online.cs`, `Assets/ChibiClash/CloudCode/Chibi_Clash.js`.

## 1. Published limits (fetched 2026-11-29)

| Service | Limit | Source |
|---|---|---|
| Lobby (player) | Query 1/s, Create 20/min, Join 1/s, Quick Join 1/s, Get 1/s, Get joined 1/s, Delete 2/s, Update lobby 60/min, Update player 60/min, Leave/remove 5/s, Reconnect 1/s | https://docs.unity.com/en-us/mps-sdk/rate-limits |
| Lobby heartbeat | The current page does not list heartbeat. The code assumes "5 per 30 s" and "inactive after 30 s without a heartbeat" from the older Lobby docs. **Not re-verified today.** | (old Lobby manual, now redirected to the page above) |
| Lobby, lobbies per project | **No number published** on the pages found | - |
| Relay (per authenticated player) | Create allocation 60/min, Create join code 60/min, Join 60/min, List regions 60/min | https://docs.unity.com/en-us/mps-sdk/rate-limits |
| Relay session size | Up to 150 players per host (we use 4) | https://docs.unity.com/en-us/mps-sdk/relay-limitations |
| Relay capacity | "anyone can request an allocation in any region if the region has enough capacity". **No number published** for regional capacity or allocations per project | https://docs.unity.com/en-us/mps-sdk/relay-limitations |
| Relay fair use | Game state only (no voice, video, files, proxying) | https://docs.unity.com/en-us/mps-sdk/networking/fair-usage |
| Cloud Code (player) | 600 requests/min (10/s); script max 15 s run, 128 KB script, 1 MB request, 2 MiB response. Calls made by the script to other services count against the **player's** limit for those services | https://docs.unity.com/en-us/cloud-code/3.1.0/scripts/reference/limits |
| Cloud Save custom items | The script assumes "2000 keys per custom ID". **Not re-verified today** (the Cloud Save limits page was not found at its old address) | header of `Chibi_Clash.js` |
| Authentication | **No rate-limit page found** in the current docs | - |
| Project-wide quotas, pricing | Set by the Unity plan (pay as you go past the free tier). **No hard project-wide number published** on the pages above | - |
| GitHub Pages | Site max 1 GB, soft bandwidth **100 GB per month**, deploy timeout 10 min, HTTP 429 when rate limited | https://docs.github.com/en/pages/getting-started-with-github-pages/github-pages-limits |

## 2. Call inventory

| Call (file) | When | Interval / cap | 429 handling (before fixes) |
|---|---|---|---|
| SignInAnonymously + InitializeAsync (NetworkRoomManager.SignInOnce) | first online action | once per run, shared task | none; any failure = message. **No timeout** |
| QueryLobbies, quick match (NetworkRoomManager.SearchOnce) | QUICK MATCH | once at start, then every 6-8 s while hosting with nobody joined | fixed 15 s + 0-5 s random; **not exponential** |
| JoinLobbyById (SearchOnce) | after a query | at most 2 per search | same fixed back-off |
| CreateLobby (RunHost) | nobody found | once per search round | **none**: any error ends the search with "could not create" |
| Relay CreateAllocation + GetJoinCode (RunHost, HostLinkAsync) | hosting | once per round | **none**: a busy or full region ends the flow |
| Relay JoinAllocation (ConnectAsJoiner, RunJoinLink) | joining | once | quick match: requeue (max 5); rooms: message |
| Heartbeat, quick-match lobby | while hosting | every 15 s | logged every time (log not rate-limited) |
| GetLobby, room poll (ChibiRoomService.Poll) | room screen open | every 2 s, **no jitter** | fixed 6 s |
| GetJoinedLobbies + GetLobby per room (Refresh) | rooms list | min 10 s; reads spaced 1.1 s; max 10 rooms | a busy read keeps the old snapshot; outer 429 = red message |
| UpdatePlayer / UpdateLobby (PushPlayer, UpdateLobbyData) | OK, stage, start | on press | **none**: raw "Rate limit" text shown |
| Heartbeat, rooms (ChibiRoomService.Update) | hosting rooms | every 15 s, max 2 hosted rooms | ignored |
| QueryLobbies, invite poll (ChibiNameInvites.Poll) | online menu pages | 5-6 s (jittered) | fixed 15 s + 0-5 s |
| CreateLobby beacon (ChibiNameInvites.Send) | SEND INVITE | 5 s cooldown | "too many" message (fine: user action) |
| Beacon heartbeat | invite out | 25 s, then 30.5 s | retry after 3 s |
| Cloud Code claim / check / join / stats (ChibiNameRegistry) | name save, online gate, launch | claim once per session; join once per launch | none, but every failure becomes "service unavailable" within 10 s (frame-polled timeout) |
| Friends + UpdatePlayerName (ChibiSocialManager, ChibiAccount) | sign-in, rename | on action | message |

## 3. Findings (most severe first)

### S1 - HIGH - Sign-in can hang forever (all online screens)
`NetworkRoomManager.EnsureSignedInAsync` / `SignInOnce` has no deadline. `UnityServices.InitializeAsync` or
`SignInAnonymouslyAsync` that never completes (seen with captive portals and stalled TLS on the web) leaves:
quick match on "Signing in..." (CANCEL still works), but `ChibiRoomService.Create/JoinByCode/Refresh` keep
`Working = true` forever, so every room button stays disabled until restart. The cached task is also reused, so
nothing retries. Fix: frame-polled deadline (no timer threads on WebGL), returns a clear "servers busy" message,
next call starts a fresh attempt.

### S2 - HIGH - 429 back-off is fixed, not exponential (thundering herd at peak)
`NetworkRoomManager.BackOff`, `ChibiNameInvites.Poll` and `ChibiRoomService.Poll` wait a fixed time
(15-20 s, 15-20 s, 6 s). When the project as a whole is throttled, every client keeps coming back at the same rate,
so the load never drops. The room poll's 6 s has no jitter at all. Fix: shared pure helper (`ChibiBackoff`),
exponential with jitter and a cap, reset after a success.

### S3 - HIGH - A busy service ends quick match instead of retrying
In `RunHost` (quick match) a 429 on CreateLobby, or a Relay allocation error (busy region / capacity / 429),
calls `Fail("Could not create ...")`. The player must press SEARCH AGAIN; if many players do that at once they
retry in lock-step. Also a throttled search falls straight through to hosting (one more create while throttled).
Fix: in quick match, a throttled or transient failure shows "Servers are busy, retrying in N s" and retries with
back-off (bounded attempts), instead of failing.

### S4 - HIGH (long term) - The only thing that grows with TOTAL players: Cloud Save shards
`Chibi_Clash.js` keeps names, owners and daily join markers in 256 shards per collection. With the assumed
2000 keys per custom ID that is at most about 512 000 entries per collection (the script header says about
400 000 before a shard gets close). Entries never expire. Past that, `claim` and `join` start failing with server
errors: the client turns that into "name service unavailable", and release builds then refuse online play.
Also `chibi-stats` has two hot keys (`players`, `joins`) updated by every new player and every daily launch,
under a write lock with 6 retries: under heavy concurrency increments are skipped (the counters drift low;
gameplay is not affected).
Not fixed here (server data migration, outside the client). Recommended: move the owner index and the join
markers to per-player protected data (one item per player, no shared custom ID), keep only names sharded, raise
the shard count for a new collection with a one-time migration, and replace the global counters with sharded
counters summed by `stats`.

### S5 - MEDIUM - Room poll can collide with other Lobby reads (1 Get per second)
Room poll (GetLobby every 2 s), Refresh (GetLobby every 1.1 s) and `SwitchToJoinerIfSomeoneIsWaiting`
(GetLobby) share the "Get sessions 1/s" limit. Refresh during an open room can produce 429s. Each one now backs off
(S2 fix); the poll also gets jitter so two members of a room do not poll in step.

### S6 - MEDIUM - Room actions show raw "Rate limit" text
`PushPlayer` / `UpdateLobbyData` show the exception text on 429. Updates are 60/min, so only button mashing or
project throttling reaches it. Fix: show the "servers busy" message instead of the raw text.

### S7 - LOW - Quick match pile-up on the oldest lobbies
Searchers read the 50 oldest waiting lobbies of their radius and pick at random among the 3 closest. With
thousands searching at once many try the same 3 lobbies and get LobbyFull; each search tries only 2, so a player
may need several rounds. It still converges (lobbies fill and disappear from `AvailableSlots > 0`). Fix: spread
across up to 8 equally close candidates.
Tie-break check: two waiting hosts both query; a host ignores lobbies whose id is >= its own
(`string.CompareOrdinal`), so only the host with the higher id moves; the lower one stays and is joined. Two hosts
can never swap forever. A host that already has a guest never moves. OK.

### S8 - LOW - Heartbeat failures logged every 15 s
`NetworkRoomManager.Heartbeat` logs each failure. Fix: rate-limited log (30 s).

### S9 - INFO - Rollback timing under jitter (no change needed)
- 1v1: input delay 2 frames + max prediction 8 = 10 frames (167 ms) ahead of confirmed input before a stall.
  At 150 ms RTT the one-way trip is about 4.5 frames: no stalls, rollbacks of about 3 frames.
- 3-4 players (star through the host): delay 3 + prediction 10 = 13 frames (217 ms). Guest to guest is two hops:
  at 150 ms RTT per hop the one-way is about 9 frames: inside the window.
- Every datagram carries the 16 oldest unacknowledged inputs (`ChibiNetMessage.MaxInputs`), more than the 13-frame
  window, so any burst of loss heals with the next datagram that gets through. No resend timers.
- Time dilation up to +8 % keeps peers in step. Silence timeout 5 s (rollback), 10 s (UTP), stall limit 2/3 of a
  20 s window. Web players use WebSockets (TCP): loss shows as short jitter spikes, which the 10-13 frame window
  absorbs.
- Bandwidth: 60 datagrams/s per link, under 256 bytes each (`ChibiChannelMux.MaxDatagram`), so under 15 KB/s up
  per link worst case (host of 4: 3 links).

### S10 - INFO - Per-match vs total players
Matches are peer to peer through Relay: no game server, so CPU and bandwidth per match do not grow with the number
of matches. Lobby queries are filtered by the server through indexes (S1 build tag, S2-S4 region, S5 invite hash)
and capped at 50 / 10 results, so a client's work per query is constant whatever the total player count. Rate limits
are per player. The only parts that grow with the total are S4 (Cloud Save) and the project's Relay/Lobby usage
bill (set by the Unity plan).

### S11 - INFO - GitHub Pages
100 GB per month soft limit. Each first visit downloads the engine and the base data once; content packs come
on demand after the menu. Pages sends `Cache-Control: max-age=600` (fixed): after 10 minutes the browser
revalidates (a small "not modified" reply, not a full download). Past the soft limit GitHub may stop serving or
ask for a CDN. Fix needs a different host or a CDN in front (money or another service).

## 4. Fix log

No gameplay rule, simulation or wire-format change: protocol stays 6, rules stay v27 (no version bump needed).

| Finding | Fix | Where |
|---|---|---|
| all | New pure helper `ChibiBackoff`: `Delay` (exponential, equal jitter, cap), `Jitter` (+/- spread), `IsBusyCode` (x429, x408, x500/502/503/504, x998, Relay 15010 "no suitable relay"), `ShownSeconds`. Policy numbers are its constants (Lobby 10 s base / 120 s cap, room poll 4 / 60, busy 6 / 60, 6 busy retries, 20 s sign-in deadline, 15 % poll spread) | `Assets/ChibiClash/Scripts/Netcode/ChibiBackoff.cs` |
| S1 | Sign-in wrapped in a frame-polled 20 s deadline; a timeout returns "Sign-in failed: servers are busy", the next call retries fresh | `NetworkRoomManager.cs:343`, `:352` |
| S2 | Quick-match `BackOff` is exponential + jitter, reset after a successful query | `NetworkRoomManager.cs:746`, `:682` |
| S2 | Invite poll back-off exponential + jitter, reset after a good query | `ChibiNameInvites.cs:299` |
| S2/S5 | Room poll back-off exponential + jitter, reset after a good read; shows "servers busy" after 3 throttles in a row and clears it on recovery; poll interval jittered +/- 15 %; poll failures logged at most every 30 s | `ChibiRoomService.cs:612`, `:671`, `:712`, `:724` |
| S3 | Quick match: a busy Lobby / Relay error while hosting, or a throttled search, now goes to `BusyRetry`: "Servers are busy. Retrying in N s..." with a live countdown, bounded at 6 retries, then "Servers are busy right now". CANCEL still works (flow id) | `NetworkRoomManager.cs:440`, `:455`, `:471`, `:618` |
| S6 | Room updates show the busy message instead of raw "Rate limit" text | `ChibiRoomService.cs:458`, `:475` |
| S7 | `SpreadAcross` 3 -> 8 | `NetworkRoomManager.cs:62` |
| S8 | Heartbeat failure log rate-limited (30 s) | `NetworkRoomManager.cs:939` |
| text | New keys `net.busy`, `net.busy_retry` in all 16 tables | `Assets/ChibiClash/Resources/Loc/*.json` |

Not changed on purpose:
- Heartbeat intervals (15 s rooms and quick match, 25 / 30.5 s beacon): each client's phase already differs (it
  starts when that player hosts), and jitter could push two room heartbeats closer than the assumed 5-per-30-s limit.
- Rollback numbers (S9): already inside the window at 150 ms RTT, so no change.
- Cloud Code / Cloud Save (S4): needs a server data migration. Recommended plan is in S4.

Tests: `Assets/Tests/EditMode/Editor/ChibiBackoffTests.cs` (11 tests, fixed random inputs, no RNG).
`python -P tools/ci/compile_check.py`: Assembly-CSharp OK (0 errors), Assembly-CSharp-Editor OK (0 errors).
The new tests have not been run in Unity yet (the editor belongs to the lead's session).
