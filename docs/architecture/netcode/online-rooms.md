# Online rooms: Authentication, Lobby, Relay, Unity Transport (after port step 19)

Code: `Netcode/NetworkRoomManager.cs` (rooms), `Netcode/ChibiUtpTransport.cs` (UDP pipe), `Netcode/ChibiOnlineMatch.cs`
(handshake + rollback + result, from online part 1/2), `Game/ChibiMatch.cs` (online view), `Game/GameManager.cs` (ONLINE screen).
Tests: `ChibiUtpTransportTests` (real UDP on 127.0.0.1), `ChibiOnlineMatchTests`, `ChibiRollbackSessionTests`, `ChibiSyncVerificationTests`.

## 1. Data flow

```
 local devices / camera ──► ChibiPlayerInputSource ──► 16-bit input (dir, buttons, dash, gesture)
                                                           │
                         ChibiRollbackSession: input delay 2, predict remote, save state each frame,
                         roll back + re-simulate on a misprediction, checksum every 30 frames
                                                           │  0xC7 datagram: oldest unacked inputs (≤16, delta coded)
                         ChibiChannelMux (0xC7 inputs │ 0xC9 control: Hello / Start / Ready / Leave / Reject)
                                                           │
                         ChibiUtpTransport: Unity Transport, unreliable pipeline, 256-byte datagram cap
                                                           │  DTLS (encrypted UDP)
                                                 Unity Relay server (hides both IPs)
                                                           │
                                                   the other player (same stack)
```

Both computers run the same deterministic simulation from the same inputs; only inputs travel (about 11 bytes per
datagram at 60 Hz when held inputs repeat).

## 2. Modes

| Mode | Flow |
|---|---|
| MATCHMAKING (rooms, PLAY menu) | Named rooms of 2-4 players that stay open between fights: see "Rooms" below (`ChibiRoomService`, `ChibiRoomRules`). Same-keyboard local play left the menu (user decision 2026-11-22). |
| Private room by code (API) | `NetworkRoomManager.CreatePrivateRoom(name)` / `JoinPrivateRoom(code)`: one-shot room, link on join (kept for automation). |
| QUICK MATCH (Vs Online > Solo, regional) | Battle Royale for 2-4 (protocol 6). Closest waiting host first: see "Regional matchmaking" below. Else host a public 4-seat lobby (tag `p6r25-R`, Relay allocation for 3 guests) and, while nobody has connected, search again every 6-8 s so two searching hosts meet. The host starts at once with 3 connected guests, or with 1-2 guests 20 s (`QuickFillSeconds`) after the first one connected; it then seals the transport and deletes the lobby. A 4th Relay join after that fails and goes back into the search. Guests wait up to 45 s for the Start. |
| LAN (no services) | `HostLan()` listens on UDP 7777 and shows this PC's IP; `JoinLan(ip)` connects. Same transport, handshake and rollback. |
| vs AI | offline, `ChibiCpuInputSource` (step 17). |

Once the link is up the host deletes the lobby (no third player can join), then `ChibiOnlineMatch` runs:
handshake (host decides seed/stage; both compare a hash of RulesVersion + every constant table; mismatched builds are
refused with a clear message), then rollback play, then a result decided only from the CONFIRMED state.

**2-4 players (protocol 6, star, `four-player-design.md` 2-3).** One Relay allocation `CreateAllocationAsync(guests)`
and one join code for every guest; the host's `ChibiUtpTransport` accepts up to 3 peers (`Peer(i)` per guest, also on
the WebGL wss driver) and is `Sealed` at hand-off (`NetworkRoomManager.OnGroupConnected`). The host runs
`ChibiOnlineMatch.HostGroup` + `ChibiGroupHandshake` (all Hellos, then Start with each guest's slot + Roster with every
name, then all Ready); each guest runs the ordinary joiner and checks its own seat. During play the host forwards every
player's inputs and checksums (`ChibiRollbackSession` star links) and never changes one.

Players can be anywhere with internet (Wi-Fi or mobile data, other cities or the same room): Relay connects them,
and the Relay SDK picks the server region with the best ping (QoS) automatically. No internet → the menu says so
(`NoInternetMessage`); LAN still works on one network.

### PLAY menu (2026-11-22)

Three cards: **VS ONLINE** (play styles Solo / 2v2 / Battle Royale; Solo = **QUICK MATCH**, the regional search; 2v2 and
Battle Royale say COMING SOON; room invites pop up on every page), **MATCHMAKING** (the rooms screen below) and
**VS CPU** (offline: you pick your fighter and EASY / MEDIUM / HARD, the CPU gets a random fighter, 1v1). VS ONLINE and
MATCHMAKING need 13+ and the internet (the card says why otherwise); VS CPU never does. The player-facing word
"matchmaking" now means the rooms screen; the regional search is called QUICK MATCH (code: `Page.QuickMatch`,
`StartQuickMatch`, `NetworkRoomManager.QuickMatch`).

### Rooms (`ChibiRoomService`, `ChibiRoomRules`, tests: `ChibiRoomRulesTests`)

- MATCHMAKING rooms screen: **CREATE ROOMS** and **JOIN ROOM** top right. No rooms yet → "No room create yet!" in the
  middle. CREATE ROOMS opens "ENTER THE ROOM NAME"; the room is created at once and shows as a new (glowing) block.
  JOIN ROOM opens "ENTER THE ROOM CODE" (PASTE works) and opens the room. Each block shows name, code and the 4 seats.
  Click a block to go in: room code with **COPY**, **INVITE A FRIEND BY NAME** (host), seats, fighter, stage. Host at
  most 2 rooms. BACK on every screen.
- A room is a private Lobby of **2-4 seats** (`MaxPlayers` = `ChibiRoomRules.MaxSeats` = 4) kept alive by the host's
  heartbeat (also during fights). A fight starts with **2, 3 or 4** seated players who all pressed OK (protocol 6;
  3-4 = Battle Royale, FFA). Seat 0 is the host, then join order; every guest seat connects to a launch and becomes
  that sim slot. Player data: name (no #tag), fighter, OK flag, start nonce, launch ack. Lobby data: stage, `go`
  nonce, Relay code.
- Inside: pick a fighter, press **OK** (locked in; **CHANGE** unlocks). OK unlocks only after a fresh read of the room.
  **START FIGHT** works when 2-4 are seated and all pressed OK; any player may press it (and the host presses it by
  itself once all are ready).
- SEC-001 launch lock for every seat: the host records ALL guest PlayerIds in seat order (`ChibiRoomRules.GuestIds`,
  "id|id|id"), locks the Lobby, and aborts if any seat changes (`SameFightSeats`) or a guest withdraws OK
  (`LaunchStillValid`); it waits for EVERY guest's ack (`GuestAcked`). Each guest's handshake refuses a Start whose
  player count differs from the room's seats (`expectPlayers`), besides the stage / hazards checks.
- Host start → host un-readies, opens a fresh Relay link (`HostLinkAsync(guests)`), publishes `{relay, go}`. Guest start →
  guest publishes a nonce, the host's 2 s poll launches (max 3 guest starts per 2 min). The guest sees the new `go`,
  acknowledges it (ack = go, OK off), joins (`JoinLink`) → handshake → match. No ack within 8 s or no link within
  25 s → cancelled; both press OK again. After the fight both return to the room.
- Starts only happen while the room screen is open; leaving it withdraws OK. The match uses exactly the fighter locked
  in with OK and the room's stage.
- Reviewed by network-programmer (races, stale launches, rate limits) and security-engineer (relaunch spam, hostile
  lobby data, age gate) agents; all findings fixed.

### Invite by name (`ChibiNameInvites`, `ChibiNameInviteRules`, tests: `ChibiNameInviteRulesTests`)

- Type a player's in-game name (the first-launch name, no #tag, no friendship needed). Unity Lobby only.
- Send: the inviter creates a public **beacon** lobby named `ChibiInvite`, 2 seats, closed by a random password nobody
  keeps (never full, never joinable). Public data: `inv` (index **S5**) = `"ci2:"` + 32 hex of
  SHA-256(protocol tag | lower-case invitee name); `proto`; `v` (format 2); `pl` = room code, inviter name and room
  name (sanitised), XOR a keystream from SHA-256(protocol tag | name | salt | block), hex; `s` salt; `exp` Unix expiry.
  Matchmaking uses S1-S4 and filters S1 == protocol tag, which a beacon never sets.
- One beacon per player, at most one Send per 5 s. Heartbeats at 25 s, then every 30.5 s (more than 30 s apart, so it
  adds at most one heartbeat to any 30 s window next to the room heartbeats; Lobby allows 5). Deleted after 60 s, on
  cancel, when the room is full or leaves the room list. On quit the delete may not finish: the beacon then goes
  inactive 30 s after its last heartbeat and leaves query results, and receivers drop it at its expiry anyway.
- Receive (since 2026-12-02 on every page, window and offline fight, never in an online match): the box drops down
  from the top of the screen (`GameManager.Friends.cs`), ACCEPT / DECLINE. One query every 5-6 s (jitter) on the rooms
  pages and every 10-11 s elsewhere (Lobby allows 1 per second, shared with QUICK MATCH) for S5 == my hash, 10 results, **newest first**;
  "too many requests" -> wait 15-20 s. Every field is validated (an expiry further ahead than 60 s + 90 s clock skew
  is forged); own beacons ignored; at most 3 pending; one per inviter (the newest wins); shown at most 60 s. An
  invite whose beacon is missing from a non-full page is withdrawn; a full page proves nothing (junk beacons could
  push a real one off it), so then only expiry removes it. Expired and answered invites are remembered and never
  shown again. ACCEPT returns the code and the game calls `JoinByCode` (same version and age gates as a typed code).
  DECLINE ignores that player for 60 s; 3 declines within 10 minutes pause all invites for 10 minutes. Nothing joins
  by itself. The age gate fails closed.
- Honest limits: names are self-reported and not unique, so every "Kira" sees an invite to "Kira" (the inviter's name
  is shown). The hash and mask only stop a client that lists all lobbies from reading codes; anyone who knows the
  name can read the code during the 60 s, and at worst takes the room's second seat, which the host sees. The
  invitee does not learn who else got it, and the inviter is not told about a decline.
- `ChibiRoomService.Refresh` skips beacons by their `inv` data key, not their name (a real room may be named
  "ChibiInvite").
- Verified 2026-11-22 with two instances (editor + Windows player): invite received and accepted within 4 s, the
  room filled and the match started (evidence `production/qa/evidence/2026-11-22-invite-by-name-match-*.png`).

### Regional matchmaking (`ChibiRegions`, tests: `ChibiRegionsTests`)

- **Location** = the device's region setting (`RegionInfo.CurrentRegion`, e.g. `TH`). No GPS, no IP lookup, no permission.
  Only the 2-letter code is published, as public lobby data indexed on S2, and only for matchmaking lobbies (private
  rooms publish nothing).
- **Closeness tiers** for every country in the world (UN M49): 0 same country → 1 same sub-region (TH-VN-MY-SG) →
  2 neighbouring sub-region (TH-CN/JP/IN/AU) → 3 same continent → 4 world. Unknown or forged codes count as tier 4.
- **Widening search**: tier ≤ 1 at once, +1 tier every 8 s, worldwide after 24 s. A device with no region searches worldwide.
- **Search**: pass 1 asks the Lobby service for waiting lobbies of OUR country (S2 index, server-side filter, scales to
  any number of waiting players); pass 2 lists the 50 oldest waiting lobbies of this build. Candidates are ranked by
  tier, then by waiting time (oldest first, fair), and up to 3 are tried (`LobbyFull` / `LobbyNotFound` → next).
- **Two waiting hosts**: only the host whose lobby id is higher moves to the other one, so they never swap at once.
- **Load**: one search per 6-8 s per waiting player (random jitter); `RateLimited` → 15-20 s jittered back-off.
  Matches are P2P through Relay, so there is no game server to scale; the per-match cost is two clients + one Relay hop.
  Beyond very large populations, the next step is Unity Matchmaker (server-side tickets, QoS region + skill rules); the
  tiers above map directly onto its rules.

## 3. Results and disconnects

| Event | Result |
|---|---|
| KO / time-out in the confirmed state | win / loss / draw (same-tick double KO = draw, D-F1) |
| opponent quits (Leave), goes silent 5 s, or the transport drops | **you win** (decision Q4) |
| 3-4 players: a guest quits, goes silent 5 s, drops, or is the slowest past the stall limit | that player is eliminated at the exact frame the host announces; the match goes on |
| 3-4 players: the host leaves | no contest for everyone (`HostLeft`) |
| 3-4 players: the confirmed end | win = your bit in `WinnerMask`, `Place` shown |
| you quit | loss |
| checksum mismatch (desync) | no contest, no rewards |

Rewards online: PvP rules (40 win / 15 otherwise + posture), quests as offline; none for no contest.

## 4. The two known network bugs

| Bug | Status |
|---|---|
| Large packets silently cut off | Fixed (online part 1): `ChibiPacketCodec.Write` throws instead of sending a truncated datagram; receivers reject oversize; `ChibiUtpTransport` drops (and counts) any datagram over 256 bytes. Tests: `ChibiPacketCodecTests`, `Send_OversizedDatagram_IsDroppedNeverTruncated`. |
| Lag stall that froze both players | Fixed (online part 1): every datagram resends the OLDEST unacked inputs (up to 16), so a burst loss longer than the old 8-input window no longer leaves a permanent hole. Test: `BurstLossLongerThanResendWindow_BothPeersRecover` (watched failing on the old code). |

## 5. Setup needed once (needs the project owner's Unity account)

1. Unity Editor: **Edit > Project Settings > Services** → link to (or create) a Unity Cloud project.
2. Unity Dashboard (cloud.unity.com) → the project → enable **Relay**, **Lobby** and **Friends** (Authentication anonymous sign-in is on by default).
   For SIGN IN WITH GOOGLE also turn on **Unity Player Accounts** with Google as a sign-in option.
3. Both players must run the same build (the handshake refuses different rules / constants).

Until then the ONLINE screen shows exactly this instruction, and LAN play works without any setup.

## 6. Security notes (P2P, no authority)

- No camera claim travels in the packet (protocol 3: bit 15 is the Special button, the old self-reported PoseVerified bit is gone); every gesture action has the same gates as buttons (gesture-conversion.md).
- Inputs are sanitised on receive; datagrams with a wrong magic, truncated, oversize or acking frames we never sent are dropped.
- A desync is a no contest, so a modified client cannot convert a forged checksum into a win.
- Honest limit: with two peers and no server, a player who pulls their own cable makes the OTHER player win (Q4),
  which is the intended rule; ranked play would need a server-side replay check.
