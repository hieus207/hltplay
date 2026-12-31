// AppController.Match.cs : what every client does as a member of a room (launch its game when the host says so,
// answer about saves, report its status, protect saves when somebody is lost), and how the host's decisions are carried out.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace DeCheLan
{
    public sealed partial class AppController
    {
        // ------------------------------------------------------------------ member side of a start
        string _prepKey;                // plan this client prepared for
        string _launchKey;              // plan its game was started for
        string _loadFile;               // file name in savegame\ of the plan's save
        bool _haveSent, _joinWanted, _inMatchSeen;
        DateTime _needAt = DateTime.MinValue;
        RoomPhase _seenPhase;
        string _seenKey, _protectedFor;
        string _statusSent;
        DateTime _statusAt = DateTime.MinValue;
        int _stamps;
        internal string TestApp;        // tests: this client says that it is that version
        DateTime _standFrom;            // since when the clock of the own game has its value while the match runs (not paused)

        /// <summary>How long the own match has been standing although nobody paused it: the game waits for somebody. 0 = it runs, is paused, or there is none.</summary>
        int StandMs(DateTime now) { return _game.Phase == GamePhase.Playing ? (int)Math.Min(int.MaxValue, (now - _standFrom).TotalMilliseconds) : 0; }

        /// <summary>The own game takes part in the match of the room.</summary>
        bool InOwnMatch() { return CoreUtil.IsInMatch(_game.Phase) && _room != null && _room.Plan != null && _launchKey == MatchRules.PlanKey(_room.Plan); }

        void ResetMatchSide()
        {
            _prepKey = _launchKey = _loadFile = _seenKey = _protectedFor = _statusSent = null;
            _haveSent = _joinWanted = _inMatchSeen = false;
            _seenPhase = RoomPhase.Waiting;
            _record = null;
        }

        // ================================================================== the room changed
        void OnRoom()
        {
            RoomState room; bool host;
            try { room = _rooms.Room; host = _rooms.IsHost; }
            catch (Exception e) { _log.Write("room: state " + e.Message); return; }
            if (room == null) return;                   // Closed tells why
            bool first = _room == null;
            string oldHost = _room == null ? null : _room.HostId;
            _room = room;
            _isHost = host && room.HostId == _myId;
            if (first)
            {
                _busy = null;
                _page = Page.Room;
                ResetMatchSide();
                _seenPhase = room.Phase; _seenKey = MatchRules.PlanKey(room.Plan);
                _log.Write("room: in \"" + room.RoomName + "\" " + room.RoomId + " host=" + room.HostId + " phase=" + room.Phase + " members=" + room.Members.Count);
                RefreshSaves();
            }
            if (first || oldHost != room.HostId)
            {
                Member h = CoreUtil.FindMember(room, room.HostId);
                if (!first) _log.Write("room: host is now " + CoreUtil.Name(h) + (room.HostId == _myId ? " (this client)" : ""));
                Member was = CoreUtil.FindMember(room, oldHost);
                bool given = was != null && was.Online;         // the old host is still here: it gave the key away
                if (!first && room.HostId != _myId) Tell(CoreUtil.Name(h) + (given ? " cầm key, giờ là chủ phòng." : " giờ là chủ phòng."), given ? CheckLevel.Ok : CheckLevel.Warn);
                if (!first && room.HostId == _myId) Tell(given ? "Bạn được đưa key, giờ bạn là chủ phòng." : "Chủ phòng cũ mất kết nối, giờ bạn là chủ phòng.", given ? CheckLevel.Ok : CheckLevel.Warn);
                string ip = room.HostId == _myId ? _myIp : (h == null ? null : h.Ip);
                if (ip != null && (_set.LastRoomId != room.RoomId || _set.LastRoomIp != ip))
                {
                    _set.LastRoomId = room.RoomId; _set.LastRoomIp = ip;
                    _set.LastRoomPort = first ? _joinPort : 0;
                    SaveSettings();
                }
            }
            if (_isHost && _brain == null) { _brain = new HostBrain(_myId); _log.Write("room: this client runs the room"); }
            if (!_isHost) _brain = null;
            if (room.Plan != null && (_record == null || _record.MatchId != room.Plan.MatchId))
            {
                try { _record = _store.ReadMatch(room.Plan.MatchId); } catch { _record = null; }
            }
            if (_isHost && _pendingResume != null && first) { SaveInfo s = _pendingResume; _pendingResume = null; PutSave(s); }
            foreach (Member m in room.Members) if (m.Status != null) _apps[m.Id] = m.Status.App;
            TellEndAgain(first);
            MemberStep();
            EndStep(_clock.UtcNow);
            HostStep();
            PushStatus(first);
        }

        // ================================================================== member
        void ToHost(string kind, string body)
        {
            if (_room == null) return;
            if (_isHost && _brain != null) { _brain.OnMessage(new RoomMessage { FromId = _myId, Kind = kind, Body = body }); return; }
            _rooms.Send(_room.HostId, kind, body);
        }

        DateTime _readyAt = DateTime.MinValue;

        void MemberStep()
        {
            RoomState room = _room;
            if (room == null) return;
            MatchPlan plan = room.Plan;
            string key = MatchRules.PlanKey(plan);
            DateTime now = _clock.UtcNow;

            // nobody has to press "ready" any more, but a host up to 0.3.2 still waits for it
            Member self = Open(room) ? CoreUtil.FindMember(room, _myId) : null;
            if (self != null && !self.Ready && (now - _readyAt).TotalMilliseconds >= 1000)
            {
                _readyAt = now;
                _rooms.UpdateMe(delegate(Member m) { m.Ready = true; });
            }

            if (room.Phase != _seenPhase || key != _seenKey)
            {
                if (_page == Page.Setup && room.Phase != _seenPhase && room.Phase != RoomPhase.Waiting) _page = Page.Room;      // the match starts or stops: that has to be seen
                _log.Write("room: phase " + _seenPhase + " -> " + room.Phase + " plan=" + key + (room.PhaseNote == null ? "" : " note=" + room.PhaseNote));
                if (_seenPhase == RoomPhase.Preparing && room.Phase == RoomPhase.Waiting && _launchKey == _seenKey && _launchKey != null
                    && (CoreUtil.IsBeforeMatch(_game.Phase) || CoreUtil.IsInMatch(_game.Phase) || _game.Phase == GamePhase.Failed))      // in the match already: it was cancelled all the same
                    Drv("Close (the start was cancelled)", delegate { _driver.Close(); });
                if (_seenPhase == RoomPhase.Preparing && room.Phase == RoomPhase.Playing && plan != null && !plan.Order.Contains(_myId) && _launchKey == key
                    && (CoreUtil.IsBeforeMatch(_game.Phase) || _game.Phase == GamePhase.Failed))
                { Drv("Close (they started without us)", delegate { _driver.Close(); }); Tell("Mọi người đã bắt đầu trận không có bạn vì game của bạn chưa vào kịp.", CheckLevel.Warn); }
                if (_seenPhase == RoomPhase.Playing && room.Phase == RoomPhase.Interrupted && plan != null)
                    ProtectNewest(_record != null && _record.MatchId == plan.MatchId ? _record.DroppedAtMs : 0);
                if ((_seenPhase == RoomPhase.Playing || _seenPhase == RoomPhase.Interrupted) && room.Phase == RoomPhase.Waiting)
                {
                    if (_set.LastMatchId != null) { _set.LastMatchId = null; SaveSettings(); }    // the match is over: nothing to continue
                    RefreshSaves();
                }
                _seenPhase = room.Phase; _seenKey = key;
            }

            if (room.Phase != RoomPhase.Preparing || plan == null || !plan.Order.Contains(_myId)) return;
            if (_prepKey != key)
            {
                _prepKey = key; _haveSent = false; _joinWanted = false; _loadFile = null; _needAt = DateTime.MinValue; _inMatchSeen = false;
                if (plan.Mode == MatchMode.Load) RefreshSaves();
            }
            if (plan.Mode == MatchMode.Load && !_haveSent && plan.Save != null)
            {
                SaveInfo local = LocalByHash(plan.Save.Hash);
                if (local != null)
                {
                    _loadFile = Path.GetFileName(local.File);
                    _haveSent = true;
                    _log.Write("match " + key + ": save is here as " + _loadFile);
                    ToHost("have", key + "|" + plan.Save.Hash);
                }
                else if ((now - _needAt).TotalMilliseconds >= MatchRules.FileRepeatMs)
                {
                    _needAt = now;
                    _log.Write("match " + key + ": asking for save " + plan.Save.Hash);
                    ToHost("need", key + "|" + plan.Save.Hash);
                }
            }
        }

        GameVariant PickVariant(string group)
        {
            if (!GameUsable) return null;
            List<GameVariant> v = _setup.Game.Variants;
            for (int i = 0; i < v.Count; i++) if (v[i].DataGroup == group) return v[i];
            return null;
        }

        void DoLaunch(MatchPlan plan, string key)
        {
            RoomState room = _room;
            GameVariant v = PickVariant(room.DataGroup);
            string me = string.IsNullOrEmpty(_set.Nickname) ? "một người" : _set.Nickname;
            if (v == null)
            {
                _log.Write("match " + key + ": no variant for group " + room.DataGroup);
                ToHost("fail", key + "|Máy của " + me + " không có " + CoreUtil.GroupName(room.DataGroup) + " nên không mở được game. Chủ phòng đổi bản dữ liệu, hoặc " + me + " chọn thư mục game khác.");
                return;
            }
            if (plan.Mode == MatchMode.Load && _loadFile == null)
            {
                _log.Write("match " + key + ": told to launch without the save");
                ToHost("fail", key + "|Máy của " + me + " chưa nhận được bản lưu. Bấm Bắt đầu để gửi lại.");
                return;
            }
            int index = plan.Order.IndexOf(_myId);
            Member creator = CoreUtil.FindMember(room, plan.Order[0]);
            Member self = CoreUtil.FindMember(room, _myId);
            GameLaunch g = new GameLaunch();
            g.Variant = v;
            g.Quiet = true;
            g.PlayerName = CoreUtil.GameName(_set.Nickname);
            g.SessionName = plan.SessionName;
            g.CreatesSession = index == 0;
            g.HostIp = creator == null ? null : creator.Ip;
            g.ExpectedNumber = index + 1;
            g.TotalPlayers = plan.Order.Count;
            if (plan.Mode == MatchMode.New && self != null) g.Team = self.Seat % 2 == 1 ? 1 : 2;       // the two columns of the room
            if (plan.Mode == MatchMode.New && plan.Colours != null && index < plan.Colours.Count) g.Colour = plan.Colours[index];
            if (plan.Mode == MatchMode.New && g.CreatesSession)
                foreach (string id in plan.Order)
                {
                    Member m = CoreUtil.FindMember(room, id); int row = m == null ? 0 : MatchRules.ColourOfSeat(m.Seat);
                    if (id != _myId && row > 1) g.Rows.Add(new KeyValuePair<int, string>(row, CoreUtil.GameName(m.Nickname)));       // row 1 is the creator's
                }
            if (plan.Mode == MatchMode.Load)
            {
                g.LoadFile = _loadFile;
                g.LoadWorldPlayer = self == null ? 0 : self.SavePlayer;
                g.LoadWorldTimeMs = plan.Save == null ? 0 : plan.Save.WorldTimeMs;
            }
            g.MatchId = plan.MatchId; g.Attempt = plan.Attempt;
            _alone = plan.Order.Count == 1 ? plan.MatchId : null;
            if (g.LoadFile != null) g.StatsBefore = LoadStats(plan.MatchId);
            g.SavePrefix = CoreUtil.SavePrefix(plan.MatchId, plan.Attempt, _opt.SaveTag);
            g.SaveDir = string.IsNullOrEmpty(_set.SaveDir) ? null : _set.SaveDir;
            g.SaveSlots = MatchRules.SaveSlots;
            g.SaveIntervalMs = MatchRules.SaveIntervalMs;
            g.FirstSlot = 0;
            g.Display = _set.Display; g.OwnDdraw = DdrawFits(v);
            g.ScreenWidth = 0;
            g.DesktopName = _opt.DesktopName;
            _launched = v; _launchKey = key; _joinWanted = false; _inMatchSeen = false; _stamps = 0;
            _log.Write("match " + key + ": launch " + Path.GetFileName(v.ExePath ?? "") + " as number " + g.ExpectedNumber + "/" + g.TotalPlayers
                + (g.CreatesSession ? " (creates the session)" : " (joins " + g.HostIp + ")") + (g.LoadFile == null ? "" : " load " + g.LoadFile + " as player " + g.LoadWorldPlayer));
            Drv("Launch", delegate { _driver.Launch(g); });
        }

        bool CreatorStraight()
        {
            Member c = _room == null || _room.Plan == null || _room.Plan.Order.Count == 0 ? null : CoreUtil.FindMember(_room, _room.Plan.Order[0]);
            return c != null && c.Status != null && c.Status.Straight;
        }

        void OnMessage(RoomMessage m)
        {
            if (m == null || m.Kind == null || _room == null) return;
            string body = m.Body ?? "";
            if (m.Kind == "have" || m.Kind == "need" || m.Kind == "fail")
            {
                if (_brain != null) { _brain.OnMessage(m); HostStep(); }
                return;
            }
            if (m.Kind == "net.file-failed")           // the room layer could not deliver a file of ours; whoever needs it asks again
            {
                _log.Write("file " + body + " did not reach " + m.FromId);
                return;
            }
            if (m.Kind == "notice")
            {
                int bar = body.IndexOf('|');
                CheckLevel level = CheckLevel.Warn;
                if (bar > 0) { try { level = (CheckLevel)Enum.Parse(typeof(CheckLevel), body.Substring(0, bar), true); } catch { } }
                Tell(bar >= 0 ? body.Substring(bar + 1) : body, level);
                return;
            }
            if (m.Kind == "stats") { OnRoomStats(m); return; }
            if (m.Kind == "detour") { OnDetour(m.FromId, body); return; }
            if (m.Kind == "record")
            {
                MatchRecord rec = CoreJson.Read<MatchRecord>(body);
                if (rec == null || string.IsNullOrEmpty(rec.MatchId)) { _log.Write("match: unreadable record from " + m.FromId); return; }
                StoreRecord(rec);
                return;
            }

            // the rest belongs to one plan; the room state that carries the plan may still be on its way
            try { RoomState fresh = _rooms.Room; if (fresh != null) _room = fresh; } catch { }
            MatchPlan plan = _room.Plan;
            string key = MatchRules.PlanKey(plan);
            string[] p = body.Split('|');
            if (key == null || p[0] != key) { _log.Write("match: \"" + m.Kind + "\" for " + p[0] + " ignored, the plan is " + key); return; }
            if (m.FromId != _room.HostId) { _log.Write("match: \"" + m.Kind + "\" from " + m.FromId + " ignored, the host is " + _room.HostId); return; }
            bool mine = plan.Order.Contains(_myId);
            switch (m.Kind)
            {
                case "launch":
                    if (!mine) break;
                    MemberStep();
                    if (_launchKey != key || (p.Length > 1 && p[1] == "again")) DoLaunch(plan, key);
                    break;
                case "list":
                    if (mine && _launchKey == key && plan.Order[0] != _myId) Drv("PrepareJoin", delegate { _driver.PrepareJoin(CreatorStraight()); });
                    break;
                case "hold":
                    if (p.Length > 2 && (CoreUtil.IsInMatch(_game.Phase) || _game.Phase == GamePhase.Finished) && _launchKey == key)
                    {
                        bool lead = p[1] == _myId, alone = lead && p[2] == "1";
                        Drv("HoldAfterDrop lead=" + lead + " alone=" + alone, delegate { _driver.HoldAfterDrop(lead, alone, p.Length > 3 ? p[3] : null); });
                    }
                    break;
                case "forget":
                    if (CoreUtil.IsInMatch(_game.Phase) && _launchKey == key) Drv("ForgetDrop", delegate { _driver.ForgetDrop(); });
                    break;
                case "playon":
                    if (CoreUtil.IsInMatch(_game.Phase) && _launchKey == key) Drv("PlayOnAfterDrop", delegate { _driver.PlayOnAfterDrop(); });
                    _protectedFor = null;
                    break;
                case "cancel":                          // nobody could be reached again: the match is over without a winner, the room goes on from the save
                    if (_launchKey == key && (CoreUtil.IsInMatch(_game.Phase) || _game.Phase == GamePhase.Loading || _game.Phase == GamePhase.Finished))
                    { Drv("Close (the match was cancelled)", delegate { _driver.Close(); }); _savesDue = true; }
                    break;
                case "join":
                    if (!mine || _launchKey != key) break;
                    if (_game.Phase == GamePhase.WaitingTurn) Drv("JoinNow", delegate { _driver.JoinNow(CreatorStraight()); });
                    else if (_game.Phase == GamePhase.Starting || _game.Phase == GamePhase.Menu) _joinWanted = true;
                    break;
                case "ready":
                    if (mine && _launchKey == key && _game.Phase == GamePhase.InLobby) Drv("ReadyUp", delegate { _driver.ReadyUp(); });
                    break;
                case "start":
                    if (mine && _launchKey == key && plan.Order[0] == _myId && _game.Phase == GamePhase.InLobby) Drv("PressStart", delegate { _driver.PressStart(); });
                    break;
                case "savenow":
                    ProtectNewest(p.Length > 1 ? CoreUtil.ParseInt(p[1], 0) : 0);
                    if (CoreUtil.IsInMatch(_game.Phase) && _launchKey == key) { Drv("SaveNow (somebody was lost)", delegate { _driver.SaveNow(); }); _savesDue = true; }
                    break;
                case "give":
                    if (p.Length < 3) break;
                    RefreshSaves();
                    SendSave(p[1], p[2]);
                    break;
            }
        }

        void SendSave(string to, string hash)
        {
            SaveInfo s = LocalByHash(hash);
            if (s == null) { _log.Write("save " + hash + " asked for " + to + " is not here"); return; }
            byte[] data = null;
            try { data = _store.ReadBytes(s); } catch (Exception e) { _log.Write("save " + hash + ": " + e.Message); }
            if (data == null || data.Length == 0) return;
            _log.Write("save " + hash + " (" + data.Length + " bytes) -> " + to);
            _rooms.SendFile(to, "save:" + hash, data);
        }

        void OnFile(FileMessage f)
        {
            if (f == null || f.FileId == null || _room == null || !f.FileId.StartsWith("save:", StringComparison.Ordinal)) return;
            string hash = f.FileId.Substring(5);
            MatchPlan plan = _room.Plan;
            string key = MatchRules.PlanKey(plan);
            if (_room.Phase != RoomPhase.Preparing || plan == null || plan.Save == null || plan.Save.Hash != hash || _haveSent)
            { _log.Write("save " + hash + " from " + f.FromId + " is not needed now"); return; }
            if (f.Data == null || CoreUtil.Sha1Hex(f.Data) != hash)
            { _log.Write("save " + hash + " from " + f.FromId + " arrived damaged"); _needAt = DateTime.MinValue; return; }
            MatchRecord rec = plan.Save.Match ?? _record;
            if (rec == null) { rec = new MatchRecord(); rec.MatchId = plan.MatchId; rec.RoomName = _room.RoomName; rec.DataGroup = _room.DataGroup; rec.Attempt = plan.Attempt; rec.StartedUtc = plan.StartedUtc; }
            SaveInfo got = null;
            try { got = _store.Import(f.Data, rec, plan.Attempt); } catch (Exception e) { _log.Write("save " + hash + ": import " + e.Message); }
            if (got == null || got.File == null)
            {
                _log.Write("save " + hash + " from " + f.FromId + " is no valid save");
                ToHost("fail", key + "|Bản lưu gửi tới máy của " + _set.Nickname + " bị hỏng. Chủ phòng hãy chọn bản lưu khác.");
                return;
            }
            _loadFile = Path.GetFileName(got.File);
            _haveSent = true;
            _log.Write("match " + key + ": save received as " + _loadFile);
            RefreshSaves();
            ToHost("have", key + "|" + hash);
            if (_brain != null) HostStep();
        }

        void StoreRecord(MatchRecord rec)
        {
            _record = rec; MatchRules.AddLooks(rec, _stats);
            try { rec.CarryDrops(_store.ReadMatch(rec.MatchId)); } catch (Exception e) { _log.Write("match: old record: " + e.Message); }
            if (_room != null && _room.Plan != null && _room.Plan.Save != null) rec.CarryDrops(_room.Plan.Save.Match);
            _log.Write("match " + rec.MatchId + ": record attempt=" + rec.Attempt + " droppedAt=" + rec.DroppedAtMs + " players=" + rec.Players.Count);
            try { _store.WriteMatch(rec); }
            catch (Exception e) { _log.Write("match: record not stored: " + e.Message); }
            if (_set.LastMatchId != rec.MatchId && _room != null && _room.Phase != RoomPhase.Waiting) { _set.LastMatchId = rec.MatchId; SaveSettings(); }
            RefreshSaves();
        }

        /// <summary>Copies the newest regular save from before the drop to the slot that the rotation never overwrites.</summary>
        void ProtectNewest(int dropClock)
        {
            if (_room == null || _room.Plan == null) return;
            MatchPlan plan = _room.Plan;
            string mark = MatchRules.PlanKey(plan) + "@" + dropClock.ToString(CultureInfo.InvariantCulture);
            if (_protectedFor == mark) return;
            RefreshSaves();
            SaveInfo best = null;
            for (int i = 0; i < _saves.Count; i++)
            {
                SaveInfo s = _saves[i];
                if (s.MatchId != plan.MatchId || s.Attempt != plan.Attempt || s.AtDrop || s.File == null) continue;
                if (dropClock > 0 && s.WorldTimeMs > dropClock) continue;
                string name = Path.GetFileNameWithoutExtension(s.File);
                if (name.EndsWith("_k", StringComparison.Ordinal)) continue;
                if (best == null || s.WorldTimeMs > best.WorldTimeMs) best = s;
            }
            if (best == null) { _log.Write("match " + mark + ": no save to protect yet"); return; }
            _protectedFor = mark;
            try
            {
                SaveInfo k = _store.Protect(best);
                _log.Write("match " + mark + ": protected " + Path.GetFileName(best.File) + " (t=" + best.WorldTimeMs + ")" + (k == null ? " FAILED" : ""));
            }
            catch (Exception e) { _log.Write("match: protect " + e.Message); }
            RefreshSaves();
        }

        // ================================================================== own game
        void OnGame()
        {
            GameStatus g;
            try { g = _driver.Status ?? new GameStatus(); }
            catch (Exception e) { _log.Write("game: status " + e.Message); return; }
            GameStatus old = _game;
            _game = g;
            if (g.WorldTimeMs != old.WorldTimeMs) _clockMoved = _clock.UtcNow;
            if (g.WorldTimeMs != old.WorldTimeMs || g.Phase != GamePhase.Playing || old.Phase != GamePhase.Playing)
            {
                if (g.WorldTimeMs != old.WorldTimeMs && g.Phase == GamePhase.Playing && old.Phase == GamePhase.Playing) Jerked(_clock.UtcNow, old.WorldTimeMs);
                _standFrom = _clock.UtcNow;
            }
            bool phaseChanged = old.Phase != g.Phase;
            if (phaseChanged) _log.Write("game: " + old.Phase + " -> " + g.Phase + " t=" + g.WorldTimeMs + (g.Error == null ? "" : " error=" + g.Error));
            OnStats(old.Phase, g.Phase);
            OnHelp(old, g);
            // before the match the room tells who went out, the own crash may only be the result of it
            bool told = g.Phase == GamePhase.Crashed && CoreUtil.IsBeforeMatch(old.Phase) && _room != null && _room.Phase == RoomPhase.Preparing;
            if (g.Error != null && g.Error != old.Error && !told) Tell(g.Error, CheckLevel.Bad);
            if (g.Phase == GamePhase.WaitingTurn && _joinWanted) { _joinWanted = false; Drv("JoinNow", delegate { _driver.JoinNow(CreatorStraight()); }); }
            if (CoreUtil.IsInMatch(g.Phase) && !_inMatchSeen)
            {
                _inMatchSeen = true;
                if (_room != null && _room.Plan != null && _launchKey == MatchRules.PlanKey(_room.Plan) && _set.LastMatchId != _room.Plan.MatchId)
                { _set.LastMatchId = _room.Plan.MatchId; SaveSettings(); }
            }
            if (g.Saves.Count != _stamps)
            {
                _stamps = g.Saves.Count; _savesDue = true;
                if (g.Saves.Count > 0)
                {
                    SaveStamp st = g.Saves[g.Saves.Count - 1];
                    _log.Write("game: saved " + st.File + " t=" + st.WorldTimeMs + " sync=" + st.Sync + (st.AtDrop ? " (at the drop)" : ""));
                    if (st.AtDrop) { RefreshSaves(); _savesDue = true; }            // offered at once, and looked at again in case the file was still busy
                }
            }
            if (g.DropAtMs > 0 && old.DropAtMs == 0)
            {
                _removedAt = _clock.UtcNow;
                _log.Write("game: the game removed a player at " + g.DropAtMs + " ms");
                ProtectNewest(g.DropAtMs);
            }
            if (_room != null) { MemberStep(); HostStep(); PushStatus(phaseChanged); }
        }

        string SetupProblem()
        {
            if (_setup == null) return "Đang kiểm tra máy.";
            if (!GameUsable) return _setup.Game != null && _setup.Game.Problem != null ? _setup.Game.Problem : "Chưa có thư mục game dùng được.";
            return null;
        }

        MemberStatus BuildStatus()
        {
            MemberStatus s = new MemberStatus();
            GameStatus g = _game;
            s.PlayerId = PlayerId; s.App = TestApp ?? Updater.Own.ToString(3);
            if (_links != null) s.Links = _linkReport.Write();
            s.Hangs = g.Hangs;
            s.Game = g.Phase; s.WorldTimeMs = g.WorldTimeMs; s.WorldPlayer = g.WorldPlayer; s.DropAtMs = g.DropAtMs; s.Straight = g.Straight; s.Number = g.Number; s.Step = g.Step; s.Error = g.Error;
            if (GameUsable)
            {
                s.Kind = _setup.Game.Kind;
                List<GameVariant> v = _setup.Game.Variants;
                for (int i = 0; i < v.Count; i++) if (v[i].DataGroup != null && !s.DataGroups.Contains(v[i].DataGroup)) s.DataGroups.Add(v[i].DataGroup);
            }
            s.SetupProblem = SetupProblem();
            s.SetupOk = s.SetupProblem == null;
            for (int i = g.Saves.Count - 1; i >= 0; i--)
                if (!g.Saves[i].AtDrop) { s.Sync = g.Saves[i].WorldTimeMs.ToString(CultureInfo.InvariantCulture) + ":" + g.Saves[i].Sync; break; }
            if (_room != null)
            {
                string a = _room.Plan == null ? null : _room.Plan.MatchId;
                string b = _room.Save == null ? null : _room.Save.MatchId;
                for (int i = 0; i < _saves.Count && s.Saves.Count < 16; i++)
                {
                    if (_saves[i].MatchId != a && _saves[i].MatchId != b) continue;
                    SaveInfo c = CoreUtil.Copy(_saves[i]);
                    c.File = null; c.Match = null;
                    s.Saves.Add(c);
                }
            }
            return s;
        }

        /// <summary>Reports the own status: at once when something other than the clock changed, else about once a second.</summary>
        void PushStatus(bool now)
        {
            if (_room == null) return;
            MemberStatus s = BuildStatus();
            int clock = s.WorldTimeMs;
            s.WorldTimeMs = 0;
            string sig = CoreJson.Write(s);
            s.WorldTimeMs = clock;
            DateTime t = _clock.UtcNow;
            bool changed = sig != _statusSent;
            if (!changed && !now && (t - _statusAt).TotalMilliseconds < 1000) return;
            if (!changed && !now)
            {
                Member me = CoreUtil.FindMember(_room, _myId);
                if (me != null && me.Status.WorldTimeMs == clock) return;        // nothing moved
            }
            _statusSent = sig; _statusAt = t;
            string ip = _myIp;
            _rooms.UpdateMe(delegate(Member m) { m.Status = CoreUtil.Copy(s); if (ip != null && m.Ip == null) m.Ip = ip; });
        }

        // ================================================================== host
        HostIn HostInput()
        {
            HostIn x = new HostIn();
            x.Room = _room; x.Now = _clock.UtcNow; x.Record = _record; x.LocalSaves = _saves;
            if (MatchOver) { x.Over = true; foreach (PlayerStats p in _stats.Players) if (p.Result == 2) x.Losers.Add(p.Name); }
            return x;
        }

        void HostStep()
        {
            if (_brain == null || _room == null || !_isHost) return;
            Apply(_brain.Tick(HostInput()));
        }

        void Apply(HostOut o)
        {
            if (o == null || !o.Any) return;
            for (int i = 0; i < o.Log.Count; i++) _log.Write("host: " + o.Log[i]);
            if (o.Record != null)
            {
                StoreRecord(o.Record);
                _rooms.Send(null, "record", CoreJson.Write(o.Record));
            }
            if (o.Edits.Count > 0)
            {
                List<Action<RoomState>> edits = o.Edits;
                _rooms.HostUpdate(delegate(RoomState r) { for (int i = 0; i < edits.Count; i++) edits[i](r); });
            }
            for (int i = 0; i < o.Msgs.Count; i++)
            {
                HostMsg m = o.Msgs[i];
                if (m.To == _myId)                      // to the host's own game: no trip through the network
                {
                    RoomMessage own = new RoomMessage { FromId = _myId, Kind = m.Kind, Body = m.Body };
                    Post(delegate { OnMessage(own); });
                }
                else _rooms.Send(m.To, m.Kind, m.Body);
            }
            for (int i = 0; i < o.Files.Count; i++) SendSave(o.Files[i].To, o.Files[i].Body);
            for (int i = 0; i < o.Notices.Count; i++) Tell(o.Notices[i].Text, o.Notices[i].Level);
        }
    }
}
