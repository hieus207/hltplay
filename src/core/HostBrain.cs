// HostBrain.cs : the decisions of the room host as a state machine without services.
// In: the room state, messages of members, the time. Out: edits of the room state, messages, files to send, the match record.
// AppController carries the outputs out. A brain is made when a client becomes host; a new host starts with an empty one
// and reads everything it needs from the room state, so it can finish or cancel what the old host began.
//
// Messages (Body always starts with the plan key "matchId:attempt"):
//   host -> member : "launch" key[|again]   start the game for this plan (again = start it once more)
//                    "list" key             joiners: the session is open, fetch the list of sessions already
//                    "join" key             joiner: enter the session now
//                    "ready" key            tick ready in the game's lobby (Load)
//                    "start" key            session creator: press start (Load)
//                    "savenow" key|clock    somebody was lost: protect the newest save and write the extra one
//                    "hold" key|lead|alone  after "savenow": game window aside; member "lead" pauses the match for all; alone=1: nobody else is left
//                    "forget" key           the player whom the game removed had left through the menu
//                    "playon" key           the match goes on without the lost player (or he is back)
//                    "cancel" key           the match is cancelled, nobody could be reached again in time: close your game (clients before 0.3.14 do not know it)
//                    "record" json          MatchRecord to store
//                    "give" key|to|hash     send your copy of this save to that member
//                    "notice" level|text    show this text
//   member -> host : "have" key|hash        the save of the plan is on my PC
//                    "need" key|hash        send it to me
//                    "fail" key|text        I cannot start (no variant, broken file)
using System;
using System.Collections.Generic;
using System.Globalization;

namespace DeCheLan
{
    public sealed class HostMsg { public string To; public string Kind; public string Body; }
    public sealed class HostNotice { public string Text; public CheckLevel Level; }

    public sealed class HostIn
    {
        public RoomState Room;
        public DateTime Now;
        public MatchRecord Record;                      // record of the room's current match as this client knows it; may be null
        public IList<SaveInfo> LocalSaves;              // valid saves on the host's PC; may be null
        public bool Over;                               // the first player lost, resigned or quit: the running match counts as over
        public List<string> Losers = new List<string>();
    }

    public sealed class HostOut
    {
        public List<Action<RoomState>> Edits = new List<Action<RoomState>>();   // one atomic HostUpdate
        public List<HostMsg> Msgs = new List<HostMsg>();
        public List<HostMsg> Files = new List<HostMsg>();                       // To = member, Body = hash of a save the host has
        public List<HostNotice> Notices = new List<HostNotice>();               // for the host's own window
        public List<string> Log = new List<string>();
        public MatchRecord Record;                      // not null: store it and spread it
        public bool Any { get { return Edits.Count + Msgs.Count + Files.Count + Notices.Count + Log.Count > 0 || Record != null; } }
    }

    public sealed class HostBrain
    {
        enum Stage { None, Files, Launch, Creator, Join, Lobby, Loading, Match }

        readonly string _me;
        string _key;                                    // plan this brain works on
        Stage _stage = Stage.None;
        DateTime _stageSince, _watchSince, _watchStart, _fileProgress, _readySent;
        string _watchSig;
        int _tries, _readyRounds;
        readonly List<string> _entered = new List<string>(), _without = new List<string>();      // _without: he did not get in, the others stay where they are
        sealed class Way { public int Tries = 1; public string Sig, On; public DateTime Start, Since, Sent = DateTime.MinValue; }      // of one joiner into the lobby of the game
        readonly Dictionary<string, Way> _ways = new Dictionary<string, Way>();
        DateTime _goneSince;
        bool _startSent; string _joinTold, _outTold;       // _outTold: who does not get in; the players decide: start without him, or the host stops
        string _lobbyTold;
        readonly List<string> _stale = new List<string>();      // their game of the start before was not closed yet when this one began
        readonly List<string> _have = new List<string>();
        readonly List<string> _fresh = new List<string>();          // members whose game was seen in a phase of this start
        readonly List<string[]> _needs = new List<string[]>();      // from, hash
        readonly Dictionary<string, DateTime> _fileSent = new Dictionary<string, DateTime>();
        readonly Dictionary<string, DateTime> _offSince = new Dictionary<string, DateTime>();
        readonly List<string> _lost = new List<string>();           // lost in this attempt
        DateTime _dropSeen;                                         // when the extra save was asked for ; MinValue = not by this brain
        readonly List<string> _lostOffline = new List<string>();    // of those: only the client was offline
        readonly List<string> _leftTold = new List<string>();
        DateTime _removedSince = DateTime.MinValue;                 // the game says that somebody was removed and nobody is known to have left
        DateTime _forgetSent = DateTime.MinValue;
        string _holdSent;                                           // lead|alone of the last "hold"
        readonly Dictionary<int, Dictionary<string, string>> _sync = new Dictionary<int, Dictionary<string, string>>();
        bool _desyncTold;
        string _failText;                                           // from a "fail" message
        DateTime _now;
        // a match that cannot go on is cancelled (MatchRules.LostLimitMs)
        DateTime _lostSince = DateTime.MinValue;                    // since when somebody of the match cannot be reached; MinValue = nobody, or not known to this brain yet
        string _lossText;                                           // who and why, the first sentence of the note
        int _leftSaid = -1;                                         // seconds of the countdown that the note shows
        bool _cancelled; DateTime _cancelSent = DateTime.MinValue;
        readonly Dictionary<string, int> _clockOf = new Dictionary<string, int>();              // match clock of every game as last reported, and since when it has that value
        readonly Dictionary<string, DateTime> _clockSince = new Dictionary<string, DateTime>();
        int _standAt;                                               // interrupted because every clock stood: the clock where they stood; 0 = for another reason
        bool _standForgiven;                                        // the host lets them play on: the game still waits for the lost one, that standstill counts for nothing

        public HostBrain(string myId) { _me = myId; }

        // ------------------------------------------------------------------ messages from members
        public void OnMessage(RoomMessage m)
        {
            if (m == null || m.Kind == null || m.Body == null) return;
            string[] p = m.Body.Split(new char[] { '|' }, 2);
            if (p.Length < 2 || p[0] != _key) return;
            if (m.Kind == "have") { if (!_have.Contains(m.FromId)) { _have.Add(m.FromId); _fileProgress = DateTime.MinValue; } }
            else if (m.Kind == "need") _needs.Add(new string[] { m.FromId, p[1] });
            else if (m.Kind == "fail") _failText = p[1];
        }

        // ------------------------------------------------------------------ wishes of the host player
        public HostOut RequestStart(HostIn x)
        {
            HostOut o = new HostOut();
            RoomState room = x.Room;
            StartCheck c = MatchRules.Evaluate(room, _me);
            if (!c.Can) { o.Notices.Add(new HostNotice { Text = c.Hint, Level = CheckLevel.Warn }); return o; }

            MatchPlan plan = new MatchPlan();
            plan.Mode = room.Mode;
            plan.StartedUtc = x.Now;
            if (room.Mode == MatchMode.Load)
            {
                plan.MatchId = room.Save.MatchId;
                int a = room.Save.Attempt;
                if (room.Save.Match != null && room.Save.Match.Attempt > a) a = room.Save.Match.Attempt;
                if (room.Plan != null && room.Plan.MatchId == plan.MatchId && room.Plan.Attempt > a) a = room.Plan.Attempt;
                if (x.Record != null && x.Record.MatchId == plan.MatchId && x.Record.Attempt > a) a = x.Record.Attempt;
                plan.Attempt = a + 1;
                plan.Save = CoreUtil.Copy(room.Save);
                plan.Save.File = null;
            }
            else
            {
                plan.MatchId = CoreUtil.NewHex(8);
                plan.Attempt = 1;
            }
            plan.Order = MatchRules.JoinOrder(room, room.Mode);
            if (plan.Mode == MatchMode.New && MatchRules.ChoosesColours(room))
                foreach (string id in plan.Order) plan.Colours.Add(MatchRules.ColourOfSeat(CoreUtil.FindMember(room, id).Seat));
            plan.SessionName = MatchRules.SessionName(plan.MatchId, plan.Attempt);

            string key = MatchRules.PlanKey(plan);
            string me = _me;
            o.Edits.Add(delegate(RoomState r)
            {
                if (r.Phase != RoomPhase.Waiting && r.Phase != RoomPhase.Interrupted) return;
                r.Phase = RoomPhase.Preparing;
                r.Plan = CoreUtil.Copy(plan);
                r.PhaseNote = plan.Mode == MatchMode.Load ? "Đang gửi bản lưu cho mọi người…" : "Đang mở game trên máy mọi người…";
            });
            o.Log.Add("start " + key + " mode=" + plan.Mode + " order=" + string.Join(",", plan.Order.ToArray()));
            ResetFor(key, x.Now);
            _stage = plan.Mode == MatchMode.Load ? Stage.Files : Stage.Launch;
            return o;
        }

        public HostOut RequestAbort(HostIn x)
        {
            HostOut o = new HostOut();
            _now = x.Now;
            if (x.Room == null || x.Room.Phase != RoomPhase.Preparing) return o;
            Fail(o, x.Room, "Chủ phòng đã dừng việc vào trận. Muốn chơi thì bấm Bắt đầu lại.", CheckLevel.Warn);
            return o;
        }

        public HostOut RequestResume(HostIn x)
        {
            HostOut o = new HostOut();
            RoomState room = x.Room;
            if (room == null || (room.Phase != RoomPhase.Interrupted && room.Phase != RoomPhase.Waiting)) return o;
            MatchRules.ResumeChoice ch = MatchRules.ChooseResume(room, _me, x.LocalSaves, x.Record);
            if (ch.Save == null)
            {
                o.Notices.Add(new HostNotice { Text = "Chưa máy nào trong phòng có bản lưu dùng được của trận này. Chờ người giữ bản lưu vào lại phòng, hoặc bắt đầu trận mới.", Level = CheckLevel.Warn });
                return o;
            }
            Prepare(o, x, ch, "Chủ phòng đã chọn chơi tiếp từ bản lưu phút " + CoreUtil.Clock(ch.Save.WorldTimeMs) + ". Đủ người thì chủ phòng bấm Bắt đầu.", null);
            return o;
        }

        /// <summary>The room is set to go on from this save: load mode, the save, everybody at the place he had. chat = also a line for everybody.</summary>
        void Prepare(HostOut o, HostIn x, MatchRules.ResumeChoice ch, string note, string chat)
        {
            SaveInfo save = CoreUtil.Copy(ch.Save);
            save.File = null;
            if (x.Record != null && x.Record.MatchId == save.MatchId) save.Match = CoreUtil.Copy(x.Record);
            DateTime now = x.Now;
            o.Edits.Add(delegate(RoomState r)
            {
                if (r.Phase != RoomPhase.Interrupted && r.Phase != RoomPhase.Waiting) return;
                r.Mode = MatchMode.Load;
                r.Save = CoreUtil.Copy(save);
                if (save.Match != null && !string.IsNullOrEmpty(save.Match.DataGroup)) r.DataGroup = save.Match.DataGroup;
                MatchRules.AssignAnew(r);
                r.PhaseNote = note;
                if (chat != null) AddChat(r, now, chat);
            });
            o.Log.Add("resume from " + save.Hash + " t=" + save.WorldTimeMs + " attempt=" + save.Attempt + " holder=" + ch.HolderId + (ch.Local ? " (local)" : ""));
        }

        // ------------------------------------------------------------------ the regular look at the room
        public HostOut Tick(HostIn x)
        {
            HostOut o = new HostOut();
            RoomState room = x.Room;
            _now = x.Now;
            if (room == null || room.HostId != _me) return o;
            for (int i = 0; i < room.Members.Count; i++)
            {
                Member m = room.Members[i];
                if (m.Online) _offSince.Remove(m.Id);
                else if (!_offSince.ContainsKey(m.Id)) _offSince[m.Id] = x.Now;
            }
            if (room.Phase != RoomPhase.Preparing && _stage != Stage.None && _stage != Stage.Match)
            {
                // a start was asked for and its edit is not in the state yet: wait a moment before believing that it got lost
                if ((x.Now - _stageSince).TotalMilliseconds <= 3000) { _needs.Clear(); return o; }
                _stage = Stage.None; _key = null;
            }
            switch (room.Phase)
            {
                case RoomPhase.Waiting:
                    WaitingTick(o, x);
                    break;
                case RoomPhase.Preparing: PrepTick(o, x); break;
                case RoomPhase.Playing: PlayTick(o, x); break;
                case RoomPhase.Interrupted: InterruptedTick(o, x); break;
            }
            _needs.Clear();
            return o;
        }

        void ResetFor(string key, DateTime now)
        {
            _key = key;
            _stage = Stage.None;
            _stageSince = _watchSince = _watchStart = _fileProgress = now;
            _readySent = DateTime.MinValue;
            _watchSig = null;
            _entered.Clear(); _without.Clear(); _ways.Clear(); _tries = 1; _readyRounds = 0;
            _goneSince = DateTime.MinValue;
            _startSent = _desyncTold = false; _joinTold = _outTold = null; _lobbyTold = null; _stale.Clear();
            _have.Clear(); _fresh.Clear(); _needs.Clear(); _fileSent.Clear();
            _lost.Clear(); _lostOffline.Clear(); _leftTold.Clear(); _sync.Clear();
            _failText = null; _holdSent = null; _removedSince = DateTime.MinValue;
            NoLoss(); _clockOf.Clear(); _clockSince.Clear(); _standForgiven = false;
        }

        /// <summary>Nobody is missing (any more): no countdown.</summary>
        void NoLoss()
        {
            _lostSince = DateTime.MinValue; _lossText = null; _leftSaid = -1; _cancelled = false; _cancelSent = DateTime.MinValue; _standAt = 0;
        }

        double OfflineMs(string id, DateTime now)
        {
            DateTime t;
            return _offSince.TryGetValue(id, out t) ? (now - t).TotalMilliseconds : 0;
        }

        void WaitingTick(HostOut o, HostIn x)
        {
            // Load with a known record: members that came in later get their number by themselves
            RoomState room = x.Room;
            if (room.Mode != MatchMode.Load || room.Save == null || room.Save.Match == null) return;
            RoomState probe = CoreUtil.Copy(room);
            MatchRules.AssignPlayers(probe);
            bool differs = false;
            for (int i = 0; i < room.Members.Count; i++) if (room.Members[i].SavePlayer != probe.Members[i].SavePlayer) differs = true;
            if (differs) o.Edits.Add(delegate(RoomState r) { if (r.Phase == RoomPhase.Waiting || r.Phase == RoomPhase.Interrupted) MatchRules.AssignPlayers(r); });
        }

        // ------------------------------------------------------------------ Preparing
        static bool Forward(GamePhase p) { return CoreUtil.IsBeforeMatch(p) || CoreUtil.IsInMatch(p); }

        bool Bad(Member m)
        {
            // a phase from before this start (the crashed game of the last match) says nothing
            return m != null && _fresh.Contains(m.Id) && !Forward(m.Status.Game);
        }

        void Watch(Member m, DateTime now, bool restart)
        {
            string sig = m == null ? "" : m.Id + "/" + m.Status.Game + "/" + m.Status.Step;
            if (restart) { _watchStart = now; _watchSince = now; _watchSig = sig; return; }
            if (sig != _watchSig) { _watchSig = sig; _watchSince = now; }
        }

        bool TimedOut(DateTime now)
        {
            return (now - _watchSince).TotalMilliseconds >= MatchRules.StepLimitMs || (now - _watchStart).TotalMilliseconds >= MatchRules.StepHardLimitMs;
        }

        void Note(HostOut o, string key, string text)
        {
            o.Edits.Add(delegate(RoomState r) { if (r.Phase == RoomPhase.Preparing && MatchRules.PlanKey(r.Plan) == key) r.PhaseNote = text; });
        }

        static void AddChat(RoomState r, DateTime now, string text)
        {
            r.Chat.Add(new ChatLine { TimeUtc = now, From = null, Text = text, System = true });
            while (r.Chat.Count > 100) r.Chat.RemoveAt(0);
        }

        void Fail(HostOut o, RoomState room, string text, CheckLevel level)
        {
            string key = MatchRules.PlanKey(room.Plan);
            DateTime now = _now;
            o.Edits.Add(delegate(RoomState r)
            {
                if (r.Phase != RoomPhase.Preparing || MatchRules.PlanKey(r.Plan) != key) return;
                r.Phase = RoomPhase.Waiting;
                r.PhaseNote = text;
                AddChat(r, now, text);
            });
            o.Msgs.Add(new HostMsg { To = null, Kind = "notice", Body = level + "|" + text });
            o.Log.Add("start " + key + " ended: " + text);
            _stage = Stage.None;
            _key = null;
        }

        void PrepTick(HostOut o, HostIn x)
        {
            RoomState room = x.Room;
            MatchPlan plan = room.Plan;
            DateTime now = x.Now;
            if (plan == null || plan.Order.Count == 0)
            {
                o.Edits.Add(delegate(RoomState r) { if (r.Phase == RoomPhase.Preparing) { r.Phase = RoomPhase.Waiting; r.PhaseNote = null; } });
                return;
            }
            string key = MatchRules.PlanKey(plan);
            List<Member> order = new List<Member>();
            for (int i = 0; i < plan.Order.Count; i++) order.Add(CoreUtil.FindMember(room, plan.Order[i]));

            if (key != _key || _stage == Stage.None || _stage == Stage.Match)
            {
                // Taken over from a host that was lost in the middle of a start.
                ResetFor(key, now);
                bool allIn = true; int inMatch = 0;
                for (int i = 0; i < order.Count; i++)
                {
                    if (order[i] == null || !order[i].Online) continue;
                    if (CoreUtil.IsInMatch(order[i].Status.Game)) inMatch++; else allIn = false;
                }
                if (allIn && inMatch > 0)
                {
                    o.Log.Add("took over start " + key + ": everybody who is left is in the match");
                    GoPlaying(o, x, key);
                }
                else
                {
                    _key = key; _stage = Stage.Creator;         // so that Fail has something to end
                    Fail(o, room, "Chủ phòng cũ mất kết nối giữa lúc vào trận nên lần vào trận này bị hủy. Chờ đủ người rồi chủ phòng mới bấm Bắt đầu lại.", CheckLevel.Warn);
                }
                return;
            }

            // ---- reasons to stop that hold in every stage
            for (int i = 0; i < order.Count; i++)
            {
                if (order[i] == null) { Fail(o, room, "Có người đã rời phòng giữa lúc vào trận nên phải dừng lại. Bấm Bắt đầu lại khi đủ người.", CheckLevel.Warn); return; }
                if (!order[i].Online && OfflineMs(order[i].Id, now) >= MatchRules.PrepOfflineMs)
                {
                    Fail(o, room, "Mất kết nối với " + CoreUtil.Name(order[i]) + " giữa lúc vào trận. Chờ " + CoreUtil.Name(order[i]) + " vào lại rồi bấm Bắt đầu lần nữa.", CheckLevel.Bad);
                    return;
                }
            }
            if (_failText != null) { string t = _failText; _failText = null; Fail(o, room, t, CheckLevel.Bad); return; }
            if (_stage >= Stage.Creator)
                for (int i = 0; i < order.Count; i++)
                {
                    if (_stale.Contains(order[i].Id) && !AtDoor(order[i])) _stale.Remove(order[i].Id);
                    if (CoreUtil.IsBeforeMatch(order[i].Status.Game) && !_fresh.Contains(order[i].Id) && !_stale.Contains(order[i].Id)) _fresh.Add(order[i].Id);
                }

            Member creator = order[0];
            switch (_stage)
            {
                case Stage.Files:
                {
                    string hash = plan.Save == null ? null : plan.Save.Hash;
                    for (int n = 0; n < _needs.Count; n++)
                    {
                        string from = _needs[n][0];
                        if (_needs[n][1] != hash || _have.Contains(from)) continue;
                        DateTime last;
                        if (_fileSent.TryGetValue(from, out last) && (now - last).TotalMilliseconds < MatchRules.FileRepeatMs - 1000) continue;
                        bool local = false;
                        if (x.LocalSaves != null) for (int s = 0; s < x.LocalSaves.Count; s++) if (x.LocalSaves[s].Hash == hash) local = true;
                        if (local && from != _me) { o.Files.Add(new HostMsg { To = from, Body = hash }); _fileSent[from] = now; o.Log.Add("save " + hash + " -> " + from); continue; }
                        string holder = null;
                        for (int i = 0; i < room.Members.Count && holder == null; i++)
                        {
                            Member m = room.Members[i];
                            if (!m.Online || m.Id == from) continue;
                            if (_have.Contains(m.Id)) { holder = m.Id; break; }
                            for (int s = 0; s < m.Status.Saves.Count; s++) if (m.Status.Saves[s].Hash == hash) { holder = m.Id; break; }
                        }
                        if (holder == null) { o.Log.Add("save " + hash + " wanted by " + from + ": nobody has it yet"); continue; }
                        o.Msgs.Add(new HostMsg { To = holder, Kind = "give", Body = key + "|" + from + "|" + hash });
                        _fileSent[from] = now;
                        o.Log.Add("save " + hash + ": " + holder + " gives it to " + from);
                    }
                    if (_fileProgress == DateTime.MinValue) _fileProgress = now;       // a "have" came in
                    List<string> missing = new List<string>();
                    for (int i = 0; i < order.Count; i++) if (!_have.Contains(order[i].Id)) missing.Add(CoreUtil.Name(order[i]));
                    if (missing.Count == 0) { _stage = Stage.Launch; _stageSince = now; goto case Stage.Launch; }
                    if ((now - _fileProgress).TotalMilliseconds >= MatchRules.FileLimitMs)
                        Fail(o, room, "Không chuyển được bản lưu tới máy của " + CoreUtil.Names(missing) + " trong " + (MatchRules.FileLimitMs / 1000) + " giây. Kiểm tra mạng giữa các máy rồi bấm Bắt đầu lại.", CheckLevel.Bad);
                    break;
                }
                case Stage.Launch:
                    o.Msgs.Add(new HostMsg { To = null, Kind = "launch", Body = key });
                    Note(o, key, "Đang mở game trên máy mọi người…");
                    _stage = Stage.Creator; _stageSince = now; _tries = 1;
                    for (int i = 0; i < order.Count; i++) if (AtDoor(order[i])) _stale.Add(order[i].Id);
                    Watch(creator, now, true);
                    break;

                case Stage.Creator:
                    if (_fresh.Contains(creator.Id) && (creator.Status.Game == GamePhase.InLobby || CoreUtil.IsInMatch(creator.Status.Game) || creator.Status.Game == GamePhase.Loading))
                    {
                        _entered.Add(creator.Id); _stageSince = now;
                        _stage = order.Count > 1 ? Stage.Join : Stage.Lobby;
                        if (order.Count > 1) o.Msgs.Add(new HostMsg { To = null, Kind = "list", Body = key });
                        break;
                    }
                    Watch(creator, now, false);
                    if (Bad(creator) || TimedOut(now))
                    {
                        if (_tries < MatchRules.JoinTries) Again(o, key, creator, now, "Game trên máy " + CoreUtil.Name(creator) + " chưa mở được phòng, đang mở lại (lần " + (_tries + 1) + ")…");
                        else Fail(o, room, "Game trên máy " + CoreUtil.Name(creator) + " không mở được phòng sau " + MatchRules.JoinTries + " lần thử" + Why(creator) + ". Xem lại phần Cài đặt trên máy đó rồi bấm Bắt đầu lại.", CheckLevel.Bad);
                    }
                    break;

                case Stage.Join:
                {
                    // New match: all at the same time, the creator's game gives everybody the row of his colour (GameLaunch.Rows). A load: one after the other, in the order of the numbers.
                    List<Member> left = new List<Member>();
                    for (int i = 0; i < order.Count; i++)
                    {
                        Member m = order[i];
                        if (_entered.Contains(m.Id))
                        {
                            if (!Bad(m)) continue;
                            if (m.Status.Game == GamePhase.Closed) Fail(o, room, CoreUtil.Name(m) + " đã thoát game khi trận chưa bắt đầu nên cả phòng về lại đây. Bấm Bắt đầu để vào lại.", CheckLevel.Warn);
                            else Fail(o, room, "Game của " + CoreUtil.Name(m) + " bị tắt giữa lúc vào trận" + Why(m) + ". Bấm Bắt đầu để thử lại.", CheckLevel.Bad);
                            return;
                        }
                        GamePhase p = m.Status.Game;
                        if (_fresh.Contains(m.Id) && (p == GamePhase.InLobby || p == GamePhase.Loading || CoreUtil.IsInMatch(p))) _entered.Add(m.Id);
                        else left.Add(m);
                    }
                    if (left.Count == 0) { _stage = Stage.Lobby; _stageSince = now; break; }
                    if (plan.Mode == MatchMode.New && order.Exists(delegate(Member m) { return _entered.Contains(m.Id) && CoreUtil.IsInMatch(m.Status.Game); }))
                    {
                        // they started in the game without the ones who are missing: that match is not ended for them
                        List<string> ids = left.ConvertAll(delegate(Member m) { return m.Id; }), names = left.ConvertAll(delegate(Member m) { return CoreUtil.Name(m); });
                        string line = "Trận bắt đầu, không có " + CoreUtil.Names(names) + ".";
                        o.Edits.Add(delegate(RoomState r)
                        {
                            if (r.Phase != RoomPhase.Preparing || MatchRules.PlanKey(r.Plan) != key || !r.Plan.Order.Contains(ids[0])) return;
                            foreach (string id in ids)
                            {
                                int at = r.Plan.Order.IndexOf(id); if (at < 0) continue;
                                r.Plan.Order.RemoveAt(at); if (at < r.Plan.Colours.Count) r.Plan.Colours.RemoveAt(at);
                            }
                            AddChat(r, now, line);
                        });
                        o.Log.Add("start " + key + ": the match runs without " + string.Join(",", ids.ToArray()));
                        return;
                    }
                    left.RemoveAll(delegate(Member m) { return _without.Contains(m.Id); });

                    for (int i = 0; i < left.Count && (i == 0 || plan.Mode == MatchMode.New); i++)
                    {
                        Member j = left[i]; Way w;
                        string sig = j.Status.Game + "/" + j.Status.Step;
                        if (!_ways.TryGetValue(j.Id, out w)) _ways[j.Id] = w = new Way { Start = now, Since = now, Sig = sig };
                        if (w.Sig != sig) { w.Sig = sig; w.Since = now; }
                        if (Bad(j) || (now - w.Since).TotalMilliseconds >= MatchRules.StepLimitMs || (now - w.Start).TotalMilliseconds >= MatchRules.StepHardLimitMs)
                        {
                            Retry(o, room, key, j, w, now);
                            if (_stage != Stage.Join) return;
                            continue;
                        }
                        if (j.Status.Game == GamePhase.Menu) w.Sent = DateTime.MinValue;           // the short way in failed, he comes through the menus and is told again
                        if (!_fresh.Contains(j.Id) || j.Status.Game != GamePhase.WaitingTurn || (now - w.Sent).TotalMilliseconds < MatchRules.JoinRepeatMs) continue;
                        o.Msgs.Add(new HostMsg { To = j.Id, Kind = "join", Body = key });
                        w.Sent = now;
                    }
                    List<string> wait = left.FindAll(delegate(Member m) { return !_without.Contains(m.Id); }).ConvertAll(delegate(Member m) { return CoreUtil.Name(m); });
                    string note = wait.Count == 0 ? _outTold : "Đang đưa mọi người vào phòng trong game (" + _entered.Count + "/" + order.Count + "), còn đợi " + CoreUtil.Names(wait) + "…";
                    if (note != null && note != _joinTold) { _joinTold = note; Note(o, key, note); }
                    break;
                }
                case Stage.Lobby:
                {
                    if (Gone(o, room, order, now)) return;
                    bool loading = false;
                    for (int i = 0; i < order.Count; i++)
                    {
                        GamePhase p = order[i].Status.Game;
                        if (p == GamePhase.Loading || CoreUtil.IsInMatch(p)) loading = true;
                    }
                    if (loading) { _stage = Stage.Loading; _stageSince = now; Note(o, key, "Đang vào trận…"); break; }
                    if (plan.Mode == MatchMode.New)
                    {
                        string tell = "Cả phòng đã vào chung phòng trong game. Chọn quân, bản đồ rồi bấm bắt đầu ngay trong game.";
                        if (_lobbyTold != tell) { _lobbyTold = tell; Note(o, key, tell); }
                        if ((now - _stageSince).TotalMilliseconds >= MatchRules.LobbyLimitMs)
                            Fail(o, room, "Đã chờ " + (MatchRules.LobbyLimitMs / 60000) + " phút mà trận chưa bắt đầu trong game nên dừng lại. Đông đủ rồi thì bấm Bắt đầu lại.", CheckLevel.Warn);
                        break;
                    }
                    if (_readyRounds == 0 || (now - _readySent).TotalMilliseconds >= MatchRules.ReadyRoundMs)
                    {
                        if (_readyRounds >= MatchRules.ReadyRounds)
                        {
                            Fail(o, room, "Game không chịu bắt đầu trận sau " + MatchRules.ReadyRounds + " lần bấm. Bấm Bắt đầu để thử lại từ đầu.", CheckLevel.Bad);
                            break;
                        }
                        o.Msgs.Add(new HostMsg { To = null, Kind = "ready", Body = key });
                        if (_readyRounds == 0) Note(o, key, "Mọi người đã vào phòng trong game, đang nạp bản lưu phút " + CoreUtil.Clock(plan.Save == null ? 0 : plan.Save.WorldTimeMs) + "…");
                        _readyRounds++; _readySent = now; _startSent = false;
                    }
                    else if (!_startSent && (now - _readySent).TotalMilliseconds >= MatchRules.StartDelayMs)
                    {
                        o.Msgs.Add(new HostMsg { To = creator.Id, Kind = "start", Body = key });
                        _startSent = true;
                    }
                    break;
                }
                case Stage.Loading:
                {
                    if (Gone(o, room, order, now)) return;
                    List<string> late = new List<string>();
                    bool back = true;
                    for (int i = 0; i < order.Count; i++)
                    {
                        if (order[i].Status.Game != GamePhase.InLobby) back = false;
                        if (!CoreUtil.IsInMatch(order[i].Status.Game)) late.Add(CoreUtil.Name(order[i]));
                    }
                    if (back) { _stage = Stage.Lobby; _stageSince = now; _lobbyTold = null; break; }       // somebody only looked at another page of the lobby
                    if (late.Count == 0) { GoPlaying(o, x, key); break; }
                    if ((now - _stageSince).TotalMilliseconds >= MatchRules.LoadLimitMs)
                        Fail(o, room, "Đã chờ " + (MatchRules.LoadLimitMs / 60000) + " phút mà " + CoreUtil.Names(late) + " chưa vào được trận. Bấm Bắt đầu để thử lại.", CheckLevel.Bad);
                    break;
                }
            }
        }

        static bool AtDoor(Member m) { GamePhase p = m.Status.Game; return p == GamePhase.Joining || p == GamePhase.InLobby || p == GamePhase.Loading; }

        /// <summary>Somebody's game is gone while all choose or load: the start is over for all. When the creator (order[0]) goes out of the lobby, the games
        /// of the others end too, R2R even crashes, and that before his own is closed (it is "loading" for 5 s): wait for him, to name the right one.</summary>
        bool Gone(HostOut o, RoomState room, List<Member> order, DateTime now)
        {
            Member who = null;
            for (int i = 0; i < order.Count; i++)
                if (Bad(order[i]) && (who == null || (who != order[0] && who.Status.Game != GamePhase.Closed && order[i].Status.Game == GamePhase.Closed))) who = order[i];
            if (who == null) { _goneSince = DateTime.MinValue; return false; }
            bool on = false;                                    // somebody is in the match: it was really started, nobody goes out
            for (int i = 0; i < order.Count; i++) if (CoreUtil.IsInMatch(order[i].Status.Game)) on = true;
            if (who != order[0] && !on)
            {
                if (_goneSince == DateTime.MinValue) _goneSince = now;
                if ((now - _goneSince).TotalMilliseconds < (order[0].Status.Game == GamePhase.Loading ? MatchRules.GoneWaitMs : 1000)) return true;
            }
            if (who.Status.Game == GamePhase.Closed)
                Fail(o, room, CoreUtil.Name(who) + " đã thoát game khi trận chưa bắt đầu nên cả phòng về lại đây. Bấm Bắt đầu để vào lại.", CheckLevel.Warn);
            else
                Fail(o, room, "Game của " + CoreUtil.Name(who) + " bị tắt trước khi trận bắt đầu" + (who.Status.Game == GamePhase.Crashed ? "" : Why(who)) + ". Bấm Bắt đầu để thử lại.", CheckLevel.Bad);
            return true;
        }

        static string Why(Member m)
        {
            return m == null || string.IsNullOrEmpty(m.Status.Error) ? "" : " (" + m.Status.Error.TrimEnd('.', ' ') + ")";
        }

        /// <summary>A joiner whose game is gone or gets nowhere: once more, the others go on meanwhile; after the last try the start is over.</summary>
        void Retry(HostOut o, RoomState room, string key, Member m, Way w, DateTime now)
        {
            string name = CoreUtil.Name(m);
            if (w.Tries < MatchRules.JoinTries)
            {
                w.Tries++; w.Start = w.Since = now; w.Sent = DateTime.MinValue;
                Relaunch(o, key, m, w.Tries);
            }
            else if (room.Plan.Mode == MatchMode.New && room.Plan.Order.Count - _without.Count >= 3)
            {
                // enough people for a match without him: nobody's game is closed
                _without.Add(m.Id);
                string text = name + " chưa vào được phòng trong game. Mọi người có thể bắt đầu trận không có " + name + ", hoặc chủ phòng bấm Dừng vào trận rồi Bắt đầu lại để đợi. " + (m.Status.Error ?? "");
                _outTold = text; o.Edits.Add(delegate(RoomState r) { AddChat(r, now, text); });
                o.Log.Add("start " + key + ": goes on without " + m.Id + " (" + m.Status.Error + ")");
            }
            else if (m.Status.Game == GamePhase.Failed && m.Status.Error != null && m.Status.Error.Contains(", file "))         // GameDriver.Open: the game ended by itself, every way to show it was tried
                Fail(o, room, "Máy của " + name + " không mở được game nên cả phòng chưa vào trận được. " + name + " vào Cài đặt đổi sang bản game khác, hoặc rời phòng để mọi người chơi trước. " + m.Status.Error, CheckLevel.Bad);
            else Fail(o, room, name + " không vào được phòng trong game sau " + MatchRules.JoinTries + " lần thử" + Why(m) + ". Thường do tường lửa hoặc mạng giữa hai máy: xem phần Cài đặt trên máy của " + name + " rồi bấm Bắt đầu lại.", CheckLevel.Bad);
        }

        void Relaunch(HostOut o, string key, Member m, int tries)
        {
            _fresh.Remove(m.Id);
            o.Msgs.Add(new HostMsg { To = m.Id, Kind = "launch", Body = key + "|again" });
            o.Log.Add("start " + key + ": try " + tries + " for " + m.Id + " (was " + m.Status.Game + ", " + m.Status.Error + ")");
        }

        void Again(HostOut o, string key, Member m, DateTime now, string note)
        {
            _tries++;
            Relaunch(o, key, m, _tries);
            Note(o, key, note);
            Watch(m, now, true);
        }

        void GoPlaying(HostOut o, HostIn x, string key)
        {
            string doubt;
            MatchRecord rec = MatchRules.BuildRecord(x.Room, x.Record, x.Now, out doubt);
            if (doubt != null) o.Log.Add("player numbers of " + key + ": " + doubt);
            o.Record = rec;
            DateTime now = x.Now;
            bool load = x.Room.Plan.Mode == MatchMode.Load;
            o.Edits.Add(delegate(RoomState r)
            {
                if (r.Phase != RoomPhase.Preparing || MatchRules.PlanKey(r.Plan) != key) return;
                r.Phase = RoomPhase.Playing;
                r.PhaseNote = null;
                AddChat(r, now, load ? "Đã vào lại trận từ bản lưu. Game đang tạm dừng, bấm F3 để chơi tiếp." : "Trận đã bắt đầu. Game tự lưu mỗi 30 giây.");
            });
            o.Log.Add("match " + key + " is running");
            _stage = Stage.Match; _stageSince = x.Now;
            _lost.Clear(); _lostOffline.Clear(); _leftTold.Clear(); _sync.Clear(); _desyncTold = false;
            _holdSent = null; _removedSince = DateTime.MinValue;
            NoLoss(); _clockOf.Clear(); _clockSince.Clear(); _standForgiven = false;
        }

        // ------------------------------------------------------------------ Playing
        void Adopt(HostIn x, string key)
        {
            ResetFor(key, x.Now);
            _stage = Stage.Match;
            if (x.Room.Phase != RoomPhase.Interrupted) return;
            // a new host of an interrupted match: whoever is not there now is the lost one; nothing is announced again
            _lostSince = x.Now;                             // the old host knew since when; for this one the 30 seconds begin now
            MatchPlan plan = x.Room.Plan;
            for (int i = 0; i < plan.Order.Count; i++)
            {
                Member m = CoreUtil.FindMember(x.Room, plan.Order[i]);
                if (m == null || !m.Online || m.Status.Game == GamePhase.Crashed) _lost.Add(plan.Order[i]);
                if (m != null && !m.Online) _lostOffline.Add(m.Id);
            }
        }

        /// <summary>Finds members that were lost since the last look. reason: 0 none, 1 game crashed, 2 client offline, 3 the game says so.</summary>
        int FindLost(HostOut o, HostIn x, List<string> newly)
        {
            RoomState room = x.Room;
            MatchPlan plan = room.Plan;
            int reason = 0;
            for (int i = 0; i < plan.Order.Count; i++)
            {
                string id = plan.Order[i];
                if (_lost.Contains(id)) continue;
                Member m = CoreUtil.FindMember(room, id);
                if (m == null) { if (MatchRules.LeaveIsDrop) { newly.Add(id); if (reason == 0) reason = 1; } continue; }
                if (m.Status.Game == GamePhase.Crashed && m.Online) { newly.Add(id); reason = 1; }
                else if (!m.Online && OfflineMs(id, x.Now) >= MatchRules.DropGraceMs) { newly.Add(id); _lostOffline.Add(id); if (reason == 0) reason = 2; }
                else if (MatchRules.LeaveIsDrop && m.Online && _stage == Stage.Match && !CoreUtil.IsInMatch(m.Status.Game) && m.Status.Game != GamePhase.Loading && StillPlaying(room, id) > 0)
                { newly.Add(id); if (reason == 0) reason = 1; }
            }
            bool removed = false, explained = false;
            if (newly.Count == 0 && _lost.Count == 0)
                for (int i = 0; i < room.Members.Count; i++)
                    if (room.Members[i].Online && plan.Order.Contains(room.Members[i].Id) && room.Members[i].Status.DropAtMs > 0 && CoreUtil.IsInMatch(room.Members[i].Status.Game)) removed = true;
            if (removed)                                    // somebody who left through the menu is removed too: that is no drop
                for (int i = 0; i < plan.Order.Count; i++)
                {
                    Member m = CoreUtil.FindMember(room, plan.Order[i]);
                    if (m == null || (m.Online && !CoreUtil.IsInMatch(m.Status.Game) && m.Status.Game != GamePhase.Loading)) { removed = false; explained = true; }
                }
            if (explained && x.Room.Phase == RoomPhase.Playing && (x.Now - _forgetSent).TotalMilliseconds >= 3000)
            { _forgetSent = x.Now; o.Msgs.Add(new HostMsg { To = null, Kind = "forget", Body = MatchRules.PlanKey(plan) + "|" }); }
            if (!removed) _removedSince = DateTime.MinValue;
            else if (_removedSince == DateTime.MinValue) _removedSince = x.Now;
            else if ((x.Now - _removedSince).TotalMilliseconds >= MatchRules.RemovedGraceMs) reason = 3;
            return reason;
        }

        /// <summary>After a drop: the survivors' games show who it was and one of them pauses the match. Sent again when the picture changes.</summary>
        void Hold(HostOut o, RoomState room, string key, bool really)
        {
            string lead = null; int n = 0;
            for (int i = 0; i < room.Plan.Order.Count; i++)
            {
                Member m = CoreUtil.FindMember(room, room.Plan.Order[i]);
                if (m == null || !m.Online || _lost.Contains(m.Id) || !CoreUtil.IsInMatch(m.Status.Game)) continue;
                n++;
                if (lead == null) lead = m.Id;
            }
            if (lead == null) return;
            string who = "";
            foreach (string name in NamesOf(room, _lost)) who += (who.Length > 0 ? ", " : "") + CoreUtil.GameName(name);
            string what = lead + "|" + (n == 1 && really ? "1" : "0") + "|" + who;
            if (what == _holdSent) return;
            _holdSent = what;
            o.Msgs.Add(new HostMsg { To = null, Kind = "hold", Body = key + "|" + what });
        }

        static void BackToPlaying(RoomState r)
        {
            r.Phase = RoomPhase.Playing; r.PhaseNote = null;
            r.Mode = r.Plan.Mode; r.Save = r.Plan.Save == null ? null : CoreUtil.Copy(r.Plan.Save);
        }

        /// <summary>The host player decides: go on without the lost player.</summary>
        public HostOut RequestPlayOn(HostIn x)
        {
            HostOut o = new HostOut();
            RoomState room = x.Room;
            if (room == null || room.Phase != RoomPhase.Interrupted || room.Plan == null) return o;
            string key = MatchRules.PlanKey(room.Plan);
            if (key != _key || _stage != Stage.Match) Adopt(x, key);
            if (StillPlaying(room, null) == 0)
            {
                o.Notices.Add(new HostNotice { Text = "Không còn ai đang ở trong trận để đánh tiếp. Hãy chơi tiếp từ bản lưu.", Level = CheckLevel.Warn });
                return o;
            }
            DateTime now = x.Now;
            string line = "Chủ phòng cho đánh tiếp" + (_lost.Count > 0 ? ", không có " + CoreUtil.Names(NamesOf(room, _lost)) : "") + ".";
            o.Edits.Add(delegate(RoomState r)
            {
                if (r.Phase != RoomPhase.Interrupted || MatchRules.PlanKey(r.Plan) != key) return;
                BackToPlaying(r); AddChat(r, now, line);
            });
            if (x.Record != null && x.Record.MatchId == room.Plan.MatchId && x.Record.DroppedAtMs != 0) { o.Record = CoreUtil.Copy(x.Record); o.Record.DroppedAtMs = 0; }
            o.Msgs.Add(new HostMsg { To = null, Kind = "playon", Body = key + "|" });
            o.Log.Add("match " + key + ": plays on without " + string.Join(",", _lost.ToArray()));
            _holdSent = null;
            NoLoss(); _standForgiven = true;                // the game waits for the lost one for about 75 s more: no new interruption for that
            return o;
        }

        static int StillPlaying(RoomState room, string exceptId)
        {
            int n = 0;
            for (int i = 0; i < room.Members.Count; i++)
            {
                Member m = room.Members[i];
                if (m.Id == exceptId || !m.Online || (room.Plan != null && !room.Plan.Order.Contains(m.Id))) continue;
                if (CoreUtil.IsInMatch(m.Status.Game) || m.Status.Game == GamePhase.Loading) n++;
            }
            return n;
        }

        static List<string> NamesOf(RoomState room, IList<string> ids)
        {
            List<string> n = new List<string>();
            for (int i = 0; i < ids.Count; i++) n.Add(CoreUtil.NameOf(room, ids[i]));
            return n;
        }

        MatchRecord RecordWithDrop(HostIn x, int clock)
        {
            MatchRecord rec;
            string doubt;
            if (x.Record != null && x.Record.MatchId == x.Room.Plan.MatchId && x.Record.Attempt == x.Room.Plan.Attempt) rec = CoreUtil.Copy(x.Record);
            else rec = MatchRules.BuildRecord(x.Room, x.Record, x.Now, out doubt);
            _dropSeen = x.Now;
            rec.DroppedAtMs = clock; rec.DropSaveMs = clock + MatchRules.DropSaveSlackMs;
            foreach (Member m in x.Room.Members)            // a game that has already taken somebody out saves a world without him
                if (m.Online && !_lost.Contains(m.Id) && x.Room.Plan.Order.Contains(m.Id) && CoreUtil.IsInMatch(m.Status.Game) && m.Status.DropAtMs > 0) rec.DropSaveMs = 0;
            return rec;
        }

        void PlayTick(HostOut o, HostIn x)
        {
            RoomState room = x.Room;
            MatchPlan plan = room.Plan;
            if (plan == null) { o.Edits.Add(delegate(RoomState r) { if (r.Phase == RoomPhase.Playing && r.Plan == null) r.Phase = RoomPhase.Waiting; }); return; }
            string key = MatchRules.PlanKey(plan);
            if (key != _key || _stage != Stage.Match) Adopt(x, key);
            DateTime now = x.Now;
            if (x.Over) { Finish(o, key, now, x.Losers); return; }     // whoever still looks at the map may do so, a loss of the connection does not matter any more

            int stand = Stand(room, now);
            List<string> newly = new List<string>();
            int reason = FindLost(o, x, newly);
            if (reason != 0 && plan.Order.Count == 1) { Finish(o, key, now); return; }         // the lobby of the game wants two people: nothing to continue
            // 4: the clients are all there, but the games do not get on: they have lost each other, or one of them hangs
            if (reason == 0 && plan.Order.Count > 1 && !_standForgiven && stand >= MatchRules.StandLostMs) reason = 4;
            if (reason != 0)
            {
                for (int i = 0; i < newly.Count; i++) _lost.Add(newly[i]);
                int clock = MatchRules.DropClock(room, _lost);
                string who = CoreUtil.Names(NamesOf(room, _lost));
                string at = CoreUtil.Clock(clock);
                NoLoss();
                _lostSince = reason == 4 ? now.AddMilliseconds(-stand) : now;
                if (reason == 2) foreach (string id in newly) { DateTime off; if (_offSince.TryGetValue(id, out off) && off < _lostSince) _lostSince = off; }
                if (reason == 4) _standAt = clock;
                if (reason == 1) _lossText = "Game của " + who + " bị tắt đột ngột ở phút " + at + ".";
                else if (reason == 2) _lossText = who + " mất kết nối với phòng ở phút " + at + ".";
                else if (reason == 3) _lossText = "Game báo có người đã rời trận ở phút " + at + ".";
                else
                {
                    List<string> weak = LinkRules.Trouble(room, null, null, true, false).ConvertAll(delegate(Member m) { return CoreUtil.Name(m); });
                    if (weak.Count > 0) _lossText = "Trận đứng hình ở phút " + at + " vì kết nối của " + CoreUtil.Names(weak) + " có vấn đề.";
                    else _lossText = "Trận đứng hình ở phút " + at + " vì game trên các máy không nối được với nhau.";
                }
                _leftSaid = Left(now);
                string note = WaitNote(room, _leftSaid);
                o.Edits.Add(delegate(RoomState r)
                {
                    if (r.Phase != RoomPhase.Playing || MatchRules.PlanKey(r.Plan) != key) return;
                    r.Phase = RoomPhase.Interrupted;
                    r.PhaseNote = note;
                    AddChat(r, now, note);
                });
                o.Record = RecordWithDrop(x, clock);
                o.Msgs.Add(new HostMsg { To = null, Kind = "savenow", Body = key + "|" + clock.ToString(CultureInfo.InvariantCulture) });
                _holdSent = null;
                if (reason != 4) Hold(o, room, key, reason != 2);       // nobody is known to be missing: nothing to pause, the match goes on by itself when the games find each other
                o.Msgs.Add(new HostMsg { To = null, Kind = "notice", Body = CheckLevel.Bad + "|" + note });
                o.Log.Add("match " + key + " interrupted at " + clock + " ms, reason " + reason + ", lost: " + string.Join(",", _lost.ToArray()));
                return;
            }

            // ---- people who left by their own wish, and the end of the match
            int playing = StillPlaying(room, null);
            for (int i = 0; i < plan.Order.Count && playing > 0; i++)
            {
                Member m = CoreUtil.FindMember(room, plan.Order[i]);
                if (m == null || !m.Online || _leftTold.Contains(m.Id) || _lost.Contains(m.Id)) continue;
                GamePhase p = m.Status.Game;
                if (CoreUtil.IsInMatch(p) || p == GamePhase.Loading || CoreUtil.IsBeforeMatch(p)) continue;
                _leftTold.Add(m.Id);
                string line = CoreUtil.Name(m) + " đã ra khỏi trận.";
                o.Edits.Add(delegate(RoomState r) { AddChat(r, now, line); });
            }
            if (playing == 0 && (now - _stageSince).TotalMilliseconds >= 2000) { Finish(o, key, now); return; }

            CompareSync(o, x, key);
        }

        /// <summary>How long the clock of every game in the match has been standing although nobody paused, in ms; 0 = it runs, it is paused, or no game is in the match.
        /// A paused match shows Paused on every PC, so one such game is enough. Called at every look: it also remembers the clocks.</summary>
        int Stand(RoomState room, DateTime now)
        {
            int least = int.MaxValue; bool paused = false;
            foreach (string id in room.Plan.Order)
            {
                Member m = CoreUtil.FindMember(room, id);
                if (m == null || !m.Online || m.Status.Game != GamePhase.Playing)
                {
                    _clockOf.Remove(id); _clockSince.Remove(id);
                    if (m != null && m.Online && m.Status.Game == GamePhase.Paused) paused = true;
                    continue;
                }
                int seen;
                if (!_clockOf.TryGetValue(id, out seen)) { _clockOf[id] = m.Status.WorldTimeMs; _clockSince[id] = now; }
                else if (seen != m.Status.WorldTimeMs) { _clockOf[id] = m.Status.WorldTimeMs; _clockSince[id] = now; _standForgiven = false; }
                least = Math.Min(least, (int)(now - _clockSince[id]).TotalMilliseconds);
            }
            return paused || least == int.MaxValue ? 0 : least;
        }

        /// <summary>Every game that is in the match has got on beyond this clock.</summary>
        static bool Beyond(RoomState room, int clock)
        {
            int n = 0;
            foreach (string id in room.Plan.Order)
            {
                Member m = CoreUtil.FindMember(room, id);
                if (m == null || !m.Online || !CoreUtil.IsInMatch(m.Status.Game)) continue;
                if (m.Status.WorldTimeMs < clock + MatchRules.StandOverMs) return false;
                n++;
            }
            return n > 0;
        }

        /// <summary>Seconds until the match is cancelled, in steps of five: the note is not written anew every second.</summary>
        int Left(DateTime now)
        {
            double ms = MatchRules.LostLimitMs - (now - _lostSince).TotalMilliseconds;
            return ms <= 0 ? 0 : ((int)ms + 4999) / 5000 * 5;
        }

        /// <summary>The note of an interrupted match: who, what the host can do (the sentence of 0.3.13, older clients know it), and how long until it is cancelled.</summary>
        string WaitNote(RoomState room, int seconds)
        {
            string note = LossText(room);
            note += " Trận đã được lưu và đang tạm dừng, đừng ai resign. Vào đủ phòng rồi thì chủ phòng bấm “Chơi tiếp từ bản lưu”, hoặc bấm “Bỏ qua, đánh tiếp”.";
            note += " Nếu " + seconds + " giây nữa chưa nối lại được thì trận tự hủy: game trên các máy đóng lại, cả phòng về đây để chơi tiếp từ bản lưu.";
            return note;
        }

        string LossText(RoomState room)
        {
            if (_lossText != null) return _lossText;        // a host that took over does not know how it began
            if (_lost.Count > 0) return CoreUtil.Names(NamesOf(room, _lost)) + " mất kết nối.";
            return "Trận bị gián đoạn.";
        }

        static bool Chosen(RoomState room) { return room.Mode != room.Plan.Mode || !Same(room.Save, room.Plan.Save); }

        /// <summary>Nobody could be reached again in time: the match is over without a winner. Every game is closed and the room is set to go on from the newest
        /// save that has everybody in it; without such a save the room simply waits again. chosen = the host has set the room to a save already.</summary>
        void Cancel(HostOut o, HostIn x, string key, bool chosen)
        {
            RoomState room = x.Room; DateTime now = x.Now;
            _cancelled = true; _cancelSent = now;
            string text = LossText(room);
            text += " Quá " + (MatchRules.LostLimitMs / 1000) + " giây chưa nối lại được nên trận đã hủy, không tính thắng thua.";
            MatchRules.ResumeChoice ch = chosen ? null : MatchRules.ChooseResume(room, _me, x.LocalSaves, x.Record);
            if (chosen || ch.Save != null)
            {
                int clock = chosen ? (room.Save == null ? 0 : room.Save.WorldTimeMs) : ch.Save.WorldTimeMs;
                text += " Phòng đã chọn sẵn bản lưu phút " + CoreUtil.Clock(clock) + ": đủ người thì chủ phòng bấm Bắt đầu để chơi tiếp.";
                string say = text;
                if (chosen) o.Edits.Add(delegate(RoomState r) { if (r.Phase != RoomPhase.Interrupted || MatchRules.PlanKey(r.Plan) != key) return; r.PhaseNote = say; AddChat(r, now, say); });
                else Prepare(o, x, ch, text, text);
                o.Log.Add("match " + key + " cancelled: nobody came back in " + MatchRules.LostLimitMs + " ms, goes on from the save at " + clock);
            }
            else
            {
                text += " Chưa có bản lưu nào dùng được nên không chơi tiếp trận này được. Chủ phòng có thể bắt đầu trận mới.";
                string say = text;
                o.Edits.Add(delegate(RoomState r)
                {
                    if (r.Phase != RoomPhase.Interrupted || MatchRules.PlanKey(r.Plan) != key) return;
                    r.Phase = RoomPhase.Waiting; r.PhaseNote = say; AddChat(r, now, say);
                });
                o.Log.Add("match " + key + " cancelled: nobody came back in " + MatchRules.LostLimitMs + " ms, and there is no save to go on from");
                _stage = Stage.None; _key = null;
            }
            o.Msgs.Add(new HostMsg { To = null, Kind = "cancel", Body = key + "|" });
            o.Msgs.Add(new HostMsg { To = null, Kind = "notice", Body = CheckLevel.Bad + "|" + text });
        }

        /// <summary>The countdown of an interrupted match, and its end. True = the match is over for this brain.</summary>
        bool CancelTick(HostOut o, HostIn x, string key)
        {
            RoomState room = x.Room; DateTime now = x.Now;
            if (_lostSince == DateTime.MinValue) _lostSince = now;
            bool chosen = Chosen(room) && !_cancelled;
            if ((now - _lostSince).TotalMilliseconds < MatchRules.LostLimitMs)
            {
                int left = Left(now);
                if (chosen || _cancelled || left == _leftSaid) return false;       // the host has set the room to a save himself: his text stays
                _leftSaid = left;
                string note = WaitNote(room, left);
                o.Edits.Add(delegate(RoomState r) { if (r.Phase == RoomPhase.Interrupted && MatchRules.PlanKey(r.Plan) == key && !Chosen(r)) r.PhaseNote = note; });
                return false;
            }
            List<Member> open = room.Members.FindAll(delegate(Member m) { return m.Online && room.Plan.Order.Contains(m.Id) && CoreUtil.IsInMatch(m.Status.Game); });
            if (!_cancelled)
            {
                if (chosen && open.Count == 0) { _cancelled = true; return false; }     // the room is set and no game is open: nothing left to do
                Cancel(o, x, key, chosen);
                return _stage == Stage.None;
            }
            if ((now - _cancelSent).TotalMilliseconds < MatchRules.CancelRepeatMs) return false;
            foreach (Member m in open)                      // came back with his game still open, or the message was lost while the host changed
                if (MatchRules.Cancels(m.Status.App)) { _cancelSent = now; o.Msgs.Add(new HostMsg { To = m.Id, Kind = "cancel", Body = key + "|" }); }
            return false;
        }

        void Finish(HostOut o, string key, DateTime now, List<string> losers = null)
        {
            string end = losers == null || losers.Count == 0 ? "Trận đã kết thúc." : "Trận đã kết thúc, " + CoreUtil.Names(losers) + " thua.";
            o.Edits.Add(delegate(RoomState r)
            {
                if ((r.Phase != RoomPhase.Playing && r.Phase != RoomPhase.Interrupted) || MatchRules.PlanKey(r.Plan) != key) return;
                r.Phase = RoomPhase.Waiting;
                r.PhaseNote = end;
                AddChat(r, now, end);
            });
            o.Log.Add("match " + key + " is over");
            _stage = Stage.None;
            _key = null;
        }

        void CompareSync(HostOut o, HostIn x, string key)
        {
            if (_desyncTold) return;
            RoomState room = x.Room;
            for (int i = 0; i < room.Members.Count; i++)
            {
                Member m = room.Members[i];
                string s = m.Status.Sync;
                if (!m.Online || string.IsNullOrEmpty(s) || !room.Plan.Order.Contains(m.Id)) continue;
                int colon = s.IndexOf(':');
                if (colon <= 0) continue;
                int t = CoreUtil.ParseInt(s.Substring(0, colon), -1);
                if (t < 0) continue;
                Dictionary<string, string> at;
                if (!_sync.TryGetValue(t, out at)) { at = new Dictionary<string, string>(); _sync[t] = at; }
                at[m.Id] = s.Substring(colon + 1);
            }
            if (_sync.Count > 12)
            {
                int oldest = int.MaxValue;
                foreach (int t in _sync.Keys) if (t < oldest) oldest = t;
                _sync.Remove(oldest);
            }
            int badAt = -1;
            foreach (KeyValuePair<int, Dictionary<string, string>> e in _sync)
            {
                string first = null; bool differ = false;
                foreach (string v in e.Value.Values) { if (first == null) first = v; else if (v != first) differ = true; }
                if (differ && (badAt < 0 || e.Key < badAt)) badAt = e.Key;
            }
            if (badAt < 0) return;
            _desyncTold = true;
            // who is alone with its sum?
            Dictionary<string, string> sums = _sync[badAt];
            Dictionary<string, int> count = new Dictionary<string, int>();
            foreach (string v in sums.Values) { int c; count.TryGetValue(v, out c); count[v] = c + 1; }
            string major = null; int best = 0; bool tie = false;
            foreach (KeyValuePair<string, int> c in count) { if (c.Value > best) { best = c.Value; major = c.Key; tie = false; } else if (c.Value == best) tie = true; }
            List<string> odd = new List<string>(), all = new List<string>();
            foreach (KeyValuePair<string, string> s in sums) { all.Add(CoreUtil.NameOf(room, s.Key)); if (s.Value != major) odd.Add(CoreUtil.NameOf(room, s.Key)); }
            string text;
            if (sums.Count == 2 || tie) text = (sums.Count == 2 ? "Hai máy" : "Các máy") + " đã lệch nhau từ phút " + CoreUtil.Clock(badAt) + " (" + CoreUtil.Names(all) + ").";
            else text = "Máy của " + CoreUtil.Names(odd) + " đã lệch với cả phòng từ phút " + CoreUtil.Clock(badAt) + ".";
            text += " Trận trên các máy không còn giống nhau: nên dừng lại và chơi tiếp từ một bản lưu trước phút đó.";
            DateTime now = x.Now;
            o.Edits.Add(delegate(RoomState r)
            {
                if (MatchRules.PlanKey(r.Plan) != key) return;
                if (r.Phase == RoomPhase.Playing) r.PhaseNote = text;
                AddChat(r, now, text);
            });
            o.Msgs.Add(new HostMsg { To = null, Kind = "notice", Body = CheckLevel.Bad + "|" + text });
            o.Log.Add("match " + key + ": out of sync at " + badAt + " ms");
        }

        // ------------------------------------------------------------------ Interrupted
        void InterruptedTick(HostOut o, HostIn x)
        {
            RoomState room = x.Room;
            MatchPlan plan = room.Plan;
            if (plan == null) return;
            string key = MatchRules.PlanKey(plan);
            if (key != _key || _stage != Stage.Match) Adopt(x, key);
            DateTime now = x.Now;
            WaitingTick(o, x);

            int stand = Stand(room, now);
            List<string> newly = new List<string>();
            int reason = FindLost(o, x, newly);
            if (newly.Count > 0)
            {
                for (int i = 0; i < newly.Count; i++) _lost.Add(newly[i]);
                string line = (reason == 2 ? CoreUtil.Names(NamesOf(room, newly)) + " cũng mất kết nối với phòng." : "Game của " + CoreUtil.Names(NamesOf(room, newly)) + " cũng bị tắt.");
                o.Edits.Add(delegate(RoomState r) { if (MatchRules.PlanKey(r.Plan) == key) AddChat(r, now, line); });
                o.Log.Add("match " + key + ": also lost " + string.Join(",", newly.ToArray()));
            }

            bool really = false;                            // his game is gone for sure, not only his client
            for (int i = 0; i < room.Members.Count; i++)
                if (plan.Order.Contains(room.Members[i].Id) && ((_lost.Contains(room.Members[i].Id) && room.Members[i].Status.Game == GamePhase.Crashed)
                    || (room.Members[i].Online && room.Members[i].Status.DropAtMs > 0))) really = true;
            if (_standAt == 0 || _lost.Count > 0 || really) Hold(o, room, key, really);

            // the game itself says when the player was taken out: that is the exact border
            if (x.Record != null && x.Record.MatchId == plan.MatchId && x.Record.Attempt == plan.Attempt)
            {
                int removed = 0;
                for (int i = 0; i < room.Members.Count; i++)
                {
                    Member m = room.Members[i];
                    if (m.Online && plan.Order.Contains(m.Id) && CoreUtil.IsInMatch(m.Status.Game) && m.Status.DropAtMs > 0 && (removed == 0 || m.Status.DropAtMs < removed)) removed = m.Status.DropAtMs;
                }
                bool early = removed > 0 && x.Record.DropSaveMs > 0 && (now - _dropSeen).TotalMilliseconds < MatchRules.DropSaveSafeMs;   // the extra save may already be without him
                if (early || (removed > 0 && (x.Record.DroppedAtMs == 0 || removed < x.Record.DroppedAtMs)))
                {
                    o.Record = CoreUtil.Copy(x.Record);
                    if (o.Record.DroppedAtMs == 0 || removed < o.Record.DroppedAtMs) { o.Record.DroppedAtMs = removed; o.Record.DropSaveMs = 0; }
                    if (early) o.Record.DropSaveMs = 0;
                    o.Log.Add("match " + key + ": the game removed a player at " + removed + " ms");
                }
                else if (removed == 0 && !_cancelled && _standAt > 0 && _lost.Count == 0 && !Chosen(room) && Beyond(room, _standAt))
                {
                    // the clocks run again and no game has taken anybody out: the games have found each other
                    string line = "Game trên các máy đã nối lại được với nhau, trận đánh tiếp.";
                    o.Edits.Add(delegate(RoomState r)
                    {
                        if (r.Phase != RoomPhase.Interrupted || MatchRules.PlanKey(r.Plan) != key) return;
                        BackToPlaying(r); AddChat(r, now, line);
                    });
                    o.Record = CoreUtil.Copy(x.Record);
                    o.Record.DroppedAtMs = 0;
                    o.Log.Add("match " + key + ": the clocks run again, interruption taken back");
                    o.Msgs.Add(new HostMsg { To = null, Kind = "playon", Body = key + "|" });
                    NoLoss(); _holdSent = null;
                    return;
                }
                else if (removed == 0 && !_cancelled && MatchRules.HealWhenBack && _lost.Count > 0 && _lost.Count == _lostOffline.Count && !Chosen(room) && stand < MatchRules.StandLostMs)
                {
                    // only clients were away, their games never left the match (and get on, or are paused), and nobody asked for a restart from a save
                    bool allBack = true;
                    for (int i = 0; i < _lost.Count; i++)
                    {
                        Member m = CoreUtil.FindMember(room, _lost[i]);
                        if (m == null || !m.Online || !CoreUtil.IsInMatch(m.Status.Game)) allBack = false;
                    }
                    if (allBack)
                    {
                        string line = CoreUtil.Names(NamesOf(room, _lost)) + " đã kết nối lại, trận vẫn nguyên vẹn.";
                        o.Edits.Add(delegate(RoomState r)
                        {
                            if (r.Phase != RoomPhase.Interrupted || MatchRules.PlanKey(r.Plan) != key) return;
                            BackToPlaying(r); AddChat(r, now, line);
                        });
                        o.Record = CoreUtil.Copy(x.Record);
                        o.Record.DroppedAtMs = 0;
                        o.Log.Add("match " + key + ": everybody is back, interruption taken back");
                        o.Msgs.Add(new HostMsg { To = null, Kind = "playon", Body = key + "|" });
                        _lost.Clear(); _lostOffline.Clear(); _holdSent = null;
                        NoLoss();
                        return;
                    }
                }
            }

            if (CancelTick(o, x, key)) return;

            // the others played to the end
            bool finished = false;
            for (int i = 0; i < room.Members.Count; i++)
                if (room.Members[i].Online && plan.Order.Contains(room.Members[i].Id) && room.Members[i].Status.Game == GamePhase.Finished) finished = true;
            if (finished && StillPlaying(room, null) == 0) Finish(o, key, now);
        }

        static bool Same(SaveInfo a, SaveInfo b)
        {
            if (a == null || b == null) return a == null && b == null;
            return a.Hash == b.Hash;
        }
    }
}
