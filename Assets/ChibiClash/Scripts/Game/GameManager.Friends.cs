using System.Collections.Generic;
using UnityEngine;

namespace ChibiClash
{
    /// <summary>
    /// Friends (user request 2026-12-02): the FRIENDS window (add by friend name, answer requests, list, remove, block), an
    /// ADD button on the other players of a room, and the notice that drops down from the top of the screen on every page
    /// for a room invite or a friend request (ACCEPT / DECLINE). Services: <see cref="Netcode.ChibiSocialManager"/> (friends)
    /// and <see cref="Netcode.ChibiNameInvites"/> (room invites by name). There is no invite button on the friends list
    /// (user decision 2026-11-26): rooms invite by name.
    /// </summary>
    public partial class GameManager
    {
        bool friendsDialog;
        string friendInput = "";
        int friendsTop;
        string removeArmedId;
        float removeArmedUntil;
        float friendsConnectAt, friendsRefreshAt;
        int friendsConnectFails;
        bool friendsConnecting;
        /// <summary>Why the friends service cannot start (name taken, no service), shown in the window.</summary>
        string friendsGateError = "";
        /// <summary>Friend requests the player put aside with LATER (this run): they stay in the FRIENDS window.</summary>
        readonly HashSet<string> friendsLater = new HashSet<string>();

        /// <summary>An online match is being played (leaving it would forfeit): nothing pops up over it.</summary>
        bool InOnlineMatch => page == Page.Match && match != null && match.Online;

        /// <summary>
        /// Friends and room invites are received: online allowed, age / language / name answered, an internet connection,
        /// and no online match running or starting. Every menu page and offline fights count (user request 2026-12-02:
        /// the invite box pops up anywhere; until then only the rooms pages listened).
        /// </summary>
        bool NoticesWanted => PlayerIdentity.OnlineAllowed(Save.ageBand) && !NeedsOnboarding && !NeedsLanguage && !NeedsFirstName &&
                              page != Page.Loading && pendingOnline == null && !InOnlineMatch && InternetUp;

        /// <summary>Sign in to the friends service once it is wanted, retry later after a failure, refresh the lists now and then.</summary>
        void UpdateFriends()
        {
            if (social == null) return;
            if (friendsDialog)
            {
                // A match that starts must never find this window in front (or again after the fight).
                if (page == Page.Match || OnlineMatchStarting || roomsSvc.Launching) CloseFriendsDialog();
                else if (page == Page.Room && roomsSvc.Current != null)
                {
                    // The room page is not drawn behind the window: keep its automatic start going (host, all ready).
                    var cur = roomsSvc.Current;
                    AutoStartWhenFull(cur, roomsSvc.IsHost, roomsSvc.LocalReady, false);
                }
            }
            if (!NoticesWanted) return;
            float now = Time.unscaledTime;
            if (!social.Ready)
            {
                if (friendsConnecting || social.Working || now < friendsConnectAt) return;
                friendsConnectAt = now + Mathf.Min(600f, 30f * Mathf.Pow(2f, friendsConnectFails++)) * Random.Range(1f, 1.3f);
                ConnectFriends();
                return;
            }
            friendsConnectFails = 0;
            // Requests arrive by push; a slow refresh covers a lost push connection (a browser tab that slept).
            if (now >= friendsRefreshAt) { friendsRefreshAt = now + 60f * Random.Range(1f, 1.3f); social.Refresh(); }
        }

        async void ConnectFriends()
        {
            friendsConnecting = true;
            try
            {
                // Our friend name is the name claimed worldwide, so the claim comes first (never an unclaimed name).
                // The quiet gate: nobody asked for this, so a taken name must not open the name window (SEC-004).
                friendsGateError = await QuietNameGateAsync() ?? "";
                if (friendsGateError.Length == 0 && this != null) social.Connect();
            }
            catch (System.Exception e) { Debug.LogWarning("[Friends] connect: " + e.Message); }
            finally { friendsConnecting = false; }
        }

        void OpenFriendsDialog()
        {
            if (!PlayerIdentity.OnlineAllowed(Save.ageBand)) { Deny(Loc.T("online.locked_age")); return; }
            friendsDialog = true;
            friendInput = "";
            friendsTop = 0;
            removeArmedId = null;
            if (!social.Ready) friendsConnectAt = 0f;   // connect now
            else social.Refresh();
        }

        void CloseFriendsDialog()
        {
            friendsDialog = false;
            GUIUtility.keyboardControl = 0;
        }

        /// <summary>Index of the next friend request that still wants a notice (not put aside with LATER), or -1.</summary>
        int NextRequest()
        {
            if (social == null || !social.Ready) return -1;
            for (int i = 0; i < social.Requests.Count; i++)
                if (!friendsLater.Contains(social.Requests[i].Id)) return i;
            return -1;
        }

        // ---------------------------------------------------------------- FRIENDS button (top bar)

        /// <summary>FRIENDS button ending at <paramref name="right"/>, with the number of waiting requests. Returns its left edge.</summary>
        float FriendsButton(float right, float y, float h)
        {
            string label = Loc.T("friends.title");
            int waiting = social != null && social.Ready ? social.Requests.Count : 0;
            float w = Gui.Measure(label, 13) + 46f + (waiting > 0 ? 24f : 0f);
            var r = new Rect(right - w, y, w, h);
            bool click = Gui.Hit(r, out bool hot);
            Gui.Skew(r, hot ? new Color(0.1f, 0.16f, 0.28f, 0.95f) : new Color(0.06f, 0.1f, 0.18f, 0.95f), 0.3f);
            Gui.SkewFrame(r, hot ? Gui.Paper : waiting > 0 ? Gui.Gold : Gui.Steel, 1f, 0.3f);
            // Two heads and shoulders, drawn from shapes.
            var c = hot ? Gui.Gold : Gui.P2;
            Gui.Circle(new Rect(r.x + 12f, r.y + 5f, 7f, 7f), c);
            Gui.Circle(new Rect(r.x + 10f, r.y + 13f, 11f, 8f), c);
            Gui.Circle(new Rect(r.x + 22f, r.y + 7f, 6f, 6f), WithA(c, 0.75f));
            Gui.Circle(new Rect(r.x + 21f, r.y + 14f, 9f, 7f), WithA(c, 0.75f));
            Gui.Text(new Rect(r.x + 36f, r.y, w - 44f, h), label, 13, hot ? Gui.Gold : Gui.Paper, TextAnchor.MiddleLeft, true, false);
            if (waiting > 0)
            {
                var b = new Rect(r.xMax - 28f, r.y + 4f, 18f, 18f);
                Gui.Circle(b, Gui.P1);
                Gui.Text(b, waiting > 9 ? "9+" : waiting.ToString(), 11, Gui.Paper, TextAnchor.MiddleCenter, true, false);
            }
            if (click) OpenFriendsDialog();
            return r.x;
        }

        // ---------------------------------------------------------------- FRIENDS window

        const int FriendRows = 6;
        const float FriendRowH = 44f;

        void FriendsDialog()
        {
            var r = DialogRect(760f, 178f + FriendRows * FriendRowH + 78f);
            r.y = Mathf.Max(112f, H * 0.5f - r.height * 0.5f);
            Gui.Box(r, Gui.P2);
            Gui.Display(new Rect(r.x, r.y + 12f, r.width, 44f), Loc.T("friends.title"), 34, Gui.Paper, TextAnchor.MiddleCenter);

            // Our own friend name: this is what others type to add us.
            string mine = social.Ready && !social.NeedsName ? social.MyName : "";
            string head = mine.Length > 0 ? Loc.T("friends.your_code", mine) : !InternetUp ? Netcode.NetworkRoomManager.NoInternetMessage
                        : friendsGateError.Length > 0 ? friendsGateError : Loc.T("friends.connecting");
            Gui.Text(new Rect(r.x + 30f, r.y + 60f, r.width - 180f, 32f), head, 16, mine.Length > 0 ? Gui.Gold : Gui.Muted, TextAnchor.MiddleLeft, true, false);
            if (Gui.Button(new Rect(r.xMax - 140f, r.y + 60f, 110f, 32f), Loc.T("room.copy"), Gui.Gold, 13, mine.Length > 0) && mine.Length > 0)
            {
                GUIUtility.systemCopyBuffer = mine;
                Toast(Loc.T("friends.copied", mine));
            }

            // Add a friend by their friend name.
            bool can = social.Ready && !social.Working;
            var field = new Rect(r.x + 30f, r.y + 102f, r.width - 60f - 178f, 42f);
            GUI.SetNextControlName("FriendName");
            friendInput = GUI.TextField(field, friendInput ?? "", Netcode.ChibiSocialRules.DisplayMax, Field(18));
            bool focused = GUI.GetNameOfFocusedControl() == "FriendName";
            if (string.IsNullOrEmpty(friendInput) && !focused)
                Gui.Text(field, Loc.T("friends.add_hint"), 14, WithA(Gui.Muted, 0.85f), TextAnchor.MiddleCenter, true, false);
            string typed = (friendInput ?? "").Trim();
            bool add = Gui.Button(new Rect(field.xMax + 8f, field.y, 170f, 42f), Loc.T("friends.add"), Gui.P1, 15, can && typed.Length > 0);
            if (focused && can && typed.Length > 0 && EnterPressed()) { add = true; Event.current.Use(); }
            if (add && can && typed.Length > 0) { social.AddFriend(typed); GUIUtility.keyboardControl = 0; }

            Gui.Text(new Rect(r.x + 30f, r.y + 146f, r.width - 60f, 26f), social.Status, 13, social.StatusIsError ? Gui.Red : Gui.Muted, TextAnchor.MiddleLeft, false, false);

            // Requests first, then friends (online first).
            var list = new Rect(r.x + 30f, r.y + 174f, r.width - 60f, FriendRows * FriendRowH);
            Gui.Rect(list, WithA(Gui.Ink, 0.6f));
            int nReq = social.Requests.Count, n = nReq + social.Friends.Count;
            var e = Event.current;
            if (e.type == EventType.ScrollWheel && list.Contains(e.mousePosition))
            {
                friendsTop += e.delta.y > 0f ? 1 : -1;
                e.Use();
            }
            friendsTop = Mathf.Clamp(friendsTop, 0, Mathf.Max(0, n - FriendRows));
            if (n == 0)
                Gui.Text(list, social.Ready ? Loc.T("friends.empty") : Loc.T("friends.connecting"), 15, Gui.Muted, TextAnchor.MiddleCenter, false);
            for (int row = 0; row < FriendRows; row++)
            {
                int i = friendsTop + row;
                if (i >= n) break;
                var rr = new Rect(list.x, list.y + row * FriendRowH, list.width - 14f, FriendRowH - 2f);
                if (i < nReq) RequestRow(rr, social.Requests[i], can);
                else FriendRow(rr, social.Friends[i - nReq], can);
            }
            if (n > FriendRows)
            {
                var track = new Rect(list.xMax - 8f, list.y + 2f, 6f, list.height - 4f);
                Gui.Rect(track, WithA(Gui.Steel, 0.8f));
                float th = Mathf.Max(18f, track.height * FriendRows / n);
                Gui.Rect(new Rect(track.x, track.y + (track.height - th) * friendsTop / (n - FriendRows), track.width, th), Gui.Gold);
            }

            if (Gui.Button(new Rect(r.center.x - 120f, list.yMax + 14f, 240f, 50f), Loc.T("common.back"), Gui.Steel, 18))
            {
                UiSound.Back();
                CloseFriendsDialog();
            }
        }

        void RequestRow(Rect rr, Netcode.ChibiFriendView f, bool can)
        {
            Gui.Rect(rr, WithA(Gui.Gold, 0.14f));
            Gui.Rect(new Rect(rr.x, rr.y, 4f, rr.height), Gui.Gold);
            const float bw = 112f, gap = 8f;
            float bx = rr.xMax - 3f * bw - 2f * gap - 6f;
            Gui.Text(new Rect(rr.x + 16f, rr.y, bx - rr.x - 24f, rr.height), f.Name, 16, Gui.Paper, TextAnchor.MiddleLeft, true, false);
            if (Gui.Button(new Rect(bx, rr.y + 5f, bw, rr.height - 10f), Loc.T("invite.accept"), Gui.Green, 13, can) && can) social.AcceptRequest(f.Id);
            if (Gui.Button(new Rect(bx + bw + gap, rr.y + 5f, bw, rr.height - 10f), Loc.T("invite.decline"), Gui.Red, 13, can) && can) social.DeclineRequest(f.Id);
            if (Gui.Button(new Rect(bx + 2f * (bw + gap), rr.y + 5f, bw, rr.height - 10f), Loc.T("friends.block"), Gui.Steel, 13, can) && can) social.Block(f.Id);
        }

        void FriendRow(Rect rr, Netcode.ChibiFriendView f, bool can)
        {
            Gui.Circle(new Rect(rr.x + 14f, rr.center.y - 5f, 10f, 10f), f.Online ? Gui.Green : Gui.Steel);
            const float bw = 130f;
            Gui.Text(new Rect(rr.x + 36f, rr.y, rr.width - bw - 180f, rr.height), f.Name, 16, Gui.Paper, TextAnchor.MiddleLeft, true, false);
            Gui.Text(new Rect(rr.xMax - bw - 136f, rr.y, 120f, rr.height), f.Online ? Loc.T("friends.online") : Loc.T("friends.offline_tag"), 12,
                     f.Online ? Gui.Green : Gui.Muted, TextAnchor.MiddleRight, true, false);
            bool armed = removeArmedId == f.Id && Time.unscaledTime < removeArmedUntil;
            if (Gui.Button(new Rect(rr.xMax - bw - 6f, rr.y + 5f, bw, rr.height - 10f), armed ? Loc.T("settings.sure") : Loc.T("friends.remove"), armed ? Gui.Red : Gui.Steel, 13, can) && can)
            {
                if (armed) { removeArmedId = null; social.RemoveFriend(f.Id); }
                else { removeArmedId = f.Id; removeArmedUntil = Time.unscaledTime + 3f; }
            }
        }

        /// <summary>ADD button on another player's seat in a room (their player id is known there, so no name to type).</summary>
        void SeatAddFriend(Rect r, string playerId, string name)
        {
            if (social == null || !social.Ready || social.Knows(playerId)) return;
            if (Gui.Button(r, Loc.T("friends.add_short"), Gui.P2, 10, !social.Working) && !social.Working) social.AddFriendById(playerId, name);
        }

        // ---------------------------------------------------------------- notice from the top: room invite / friend request

        const float NoticeW = 460f, NoticeH = 156f;
        /// <summary>The answers work this long after the box arrived: a click or key press meant for the page must not answer it.</summary>
        const float NoticeArmSeconds = 0.8f;
        /// <summary>A friend request steps aside by itself (it stays in the FRIENDS window), and at most this many pop up per window.</summary>
        const float FriendNoticeSeconds = 20f, FriendNoticeWindow = 600f;
        const int FriendNoticesPerWindow = 3;
        /// <summary>The same inviter makes the arrival sound at most this often.</summary>
        const float NoticeSoundGap = 60f;
        string noticeKey = "";
        float noticeSince;
        bool noticeMouseFree;
        float acceptArmedAt = -99f;
        readonly Dictionary<string, float> noticeSounds = new Dictionary<string, float>();
        readonly List<float> friendNoticeTimes = new List<float>(FriendNoticesPerWindow);

        /// <summary>The box has been up long enough, and the mouse buttons were up since it arrived (SEC-001).</summary>
        bool NoticeArmed => noticeMouseFree && Time.unscaledTime - noticeSince >= NoticeArmSeconds;

        /// <summary>A room invite waits and we are free to answer it (SEC-003): no join / start in progress.</summary>
        bool NameInviteShown => nameInvites != null && nameInvites.Pending.Count > 0 && NoticesWanted && NoticeFree &&
                                !roomsSvc.Working && !roomsSvc.Launching && !OnlineMatchStarting;

        // Not over the FRIENDS window: the request is already a row in it.
        bool FriendRequestShown => NoticesWanted && NoticeFree && !friendsDialog && NextRequest() >= 0;

        /// <summary>The notice drops over pages and windows alike (it pops up anywhere); only the exit question and a page wipe hold it back.</summary>
        bool NoticeFree => !exitPrompt && wipeStart < 0f;

        /// <summary>Something to show at the top now (a room invite first: it runs out).</summary>
        bool NoticeShown => NameInviteShown || FriendRequestShown;

        /// <summary>The box: centred, sliding down from above the top edge (user request 2026-12-02).</summary>
        Rect NoticeRect
        {
            get
            {
                float k = Gui.EaseOut(Mathf.Clamp01((Time.unscaledTime - noticeSince) / 0.35f));
                float y = page == Page.Match ? 96f : 60f;   // under the fight HUD / under the menu bar
                return new Rect(W * 0.5f - NoticeW * 0.5f, Mathf.Lerp(-NoticeH - 30f, y, k), NoticeW, NoticeH);
            }
        }

        /// <summary>Starts the drop-down (and its sound) when a different notice becomes the one to show.</summary>
        void TrackNotice()
        {
            if (!AnyMouseHeld()) noticeMouseFree = true;
            float now = Time.unscaledTime;
            string key = "";
            if (NameInviteShown) key = "i" + nameInvites.Pending[0].InviterId;   // per inviter: a re-sent invite does not drop again
            else if (FriendRequestShown) key = "f" + social.Requests[NextRequest()].Id;
            if (key.Length > 1 && key[0] == 'f')
            {
                if (key == noticeKey)
                {
                    if (now - noticeSince > FriendNoticeSeconds) friendsLater.Add(key.Substring(1));
                    return;
                }
                // Requests from many accounts: after a few, the rest only count on the FRIENDS button (SEC-003).
                for (int i = friendNoticeTimes.Count - 1; i >= 0; i--)
                    if (now - friendNoticeTimes[i] > FriendNoticeWindow) friendNoticeTimes.RemoveAt(i);
                if (friendNoticeTimes.Count >= FriendNoticesPerWindow) { friendsLater.Add(key.Substring(1)); return; }
                friendNoticeTimes.Add(now);
            }
            if (key == noticeKey) return;
            // Hidden for a moment (a room list refresh, a wipe): the same box comes back without dropping again.
            if (key.Length == 0 && NoticeStillWaiting()) return;
            noticeKey = key;
            noticeSince = now;
            noticeMouseFree = !AnyMouseHeld();
            acceptArmedAt = -99f;
            if (key.Length == 0) return;
            if (noticeSounds.TryGetValue(key, out float last) && now - last < NoticeSoundGap) return;
            if (noticeSounds.Count > 64) noticeSounds.Clear();
            noticeSounds[key] = now;
            UiSound.LockIn();
        }

        /// <summary>The notice that was on screen is still unanswered.</summary>
        bool NoticeStillWaiting()
        {
            if (noticeKey.Length < 2) return false;
            if (noticeKey[0] == 'i')
            {
                for (int i = 0; i < nameInvites.Pending.Count; i++)
                    if (string.CompareOrdinal(noticeKey, 1, nameInvites.Pending[i].InviterId, 0, int.MaxValue) == 0) return true;
                return false;
            }
            return NextRequest() >= 0 && string.CompareOrdinal(noticeKey, 1, social.Requests[NextRequest()].Id, 0, int.MaxValue) == 0;
        }

        void DrawNotice()
        {
            var r = NoticeRect;
            Gui.Glow(new Rect(r.x - 16f, r.y - 16f, r.width + 32f, r.height + 32f), new Color(1f, 0.8f, 0.2f, 0.25f));
            Gui.Box(r, Gui.Gold);
            Gui.AutoFocus = false;   // the keyboard / pad focus never jumps here by itself (SEC-002); directions can reach it
            if (NameInviteShown) RoomInviteNotice(r);
            else FriendRequestNotice(r);
            Gui.AutoFocus = true;
        }

        /// <summary>ROOM INVITE: who invites us to which room, the seconds left, ACCEPT (join it) and DECLINE.</summary>
        void RoomInviteNotice(Rect r)
        {
            var inv = nameInvites.Pending[0];
            Gui.Display(new Rect(r.x + 16f, r.y + 8f, r.width - 32f, 30f), Loc.T("invite.title"), 24, Gui.Gold, TextAnchor.MiddleLeft);
            int left = Mathf.Max(0, Mathf.CeilToInt(inv.ExpiresAt - Time.unscaledTime));
            string from = Netcode.ChibiSocialRules.SafeDisplayName(inv.FromName);     // names come from the network:
            string room = Netcode.ChibiSocialRules.SafeRoomName(inv.RoomName);        // drawn only through the sanitisers
            Gui.Text(new Rect(r.x + 16f, r.y + 40f, r.width - 32f, 40f), Loc.T("invite.body", from, room, left), 14, Gui.Paper, TextAnchor.MiddleLeft);
            // SEC-005: names are self-reported and not unique.
            Gui.Text(new Rect(r.x + 16f, r.y + 80f, r.width - 32f, 16f), Loc.T("invite.warning"), 10, Gui.Muted, TextAnchor.MiddleLeft, false, false);
            bool contentOk = OnlineContentReady;
            if (!contentOk) NeedOnlineContent();
            bool can = !roomsSvc.Working && !roomsSvc.Launching && pendingOnline == null && contentOk;
            // In a running fight the mouse buttons attack: the first ACCEPT only pauses it and asks again (SEC-001).
            bool fighting = page == Page.Match && match != null && !match.Finished;
            bool asked = fighting && acceptArmedAt > 0f && match.Paused;
            bool armed = NoticeArmed && Time.unscaledTime - acceptArmedAt >= NoticeArmSeconds;
            float bw = (r.width - 48f) * 0.5f;
            string label = !contentOk ? OnlineContentLabel : !can ? Loc.T("common.one_moment") : asked ? Loc.T("settings.sure") : Loc.T("invite.accept");
            // No PreferNext: the box can appear over any page, and a player pressing A there must not accept by accident.
            if (Gui.Button(new Rect(r.x + 16f, r.yMax - 52f, bw, 40f), label, Gui.Green, 15, can && armed) && can && armed)
            {
                if (!fighting || asked) AcceptRoomInvite();
                else
                {
                    match.SetPaused(true);
                    acceptArmedAt = Time.unscaledTime;
                }
            }
            else if (Gui.Button(new Rect(r.xMax - 16f - bw, r.yMax - 52f, bw, 40f), Loc.T("invite.decline"), Gui.Red, 15, NoticeArmed) && NoticeArmed) nameInvites.Decline(0);
        }

        /// <summary>Join the inviter's room from any page: an offline fight or the room we are in is left first.</summary>
        void AcceptRoomInvite()
        {
            string code = nameInvites.Accept(0);
            if (string.IsNullOrEmpty(code)) return;
            friendsDialog = roomDialog = joinDialog = langDialog = nameDialog = false;   // the box also opens over windows
            GUIUtility.keyboardControl = 0;
            if (page == Page.Match) LeaveMatch(Page.Rooms);
            else if (roomsSvc.Current != null) roomsSvc.ExitToList();
            pending.cpu[0] = pending.cpu[1] = false;
            pending.training = false;
            onlineNote = "";
            roomsSvc.JoinByCode(code);
            Enter(Page.Room);   // leaving QUICK MATCH this way stops its search (Enter)
        }

        /// <summary>FRIEND REQUEST: ACCEPT, DECLINE, or LATER (keeps it in the FRIENDS window).</summary>
        void FriendRequestNotice(Rect r)
        {
            int i = NextRequest();
            if (i < 0) return;   // answered earlier in this same frame
            var f = social.Requests[i];
            Gui.Display(new Rect(r.x + 16f, r.y + 8f, r.width - 32f, 30f), Loc.T("friends.request_title"), 24, Gui.Gold, TextAnchor.MiddleLeft);
            Gui.Text(new Rect(r.x + 16f, r.y + 44f, r.width - 32f, 48f), Loc.T("friends.request_body", f.Name), 16, Gui.Paper, TextAnchor.MiddleLeft);
            bool can = !social.Working && NoticeArmed;
            float bw = (r.width - 56f) / 3f;
            if (Gui.Button(new Rect(r.x + 16f, r.yMax - 52f, bw, 40f), Loc.T("invite.accept"), Gui.Green, 15, can) && can) social.AcceptRequest(f.Id);
            else if (Gui.Button(new Rect(r.x + 28f + bw, r.yMax - 52f, bw, 40f), Loc.T("invite.decline"), Gui.Red, 15, can) && can)
            {
                friendsLater.Add(f.Id);   // asking again does not pop up again this run (it shows in the FRIENDS window)
                social.DeclineRequest(f.Id);
            }
            else if (Gui.Button(new Rect(r.x + 40f + 2f * bw, r.yMax - 52f, bw, 40f), Loc.T("friends.later"), Gui.Steel, 15, NoticeArmed) && NoticeArmed) friendsLater.Add(f.Id);
        }
    }
}
