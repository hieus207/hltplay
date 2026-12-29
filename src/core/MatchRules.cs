// MatchRules.cs : THE ONE PLACE for the rules about lost players, player numbers, saves that may be offered,
// and all time limits of a start. Everything else in the core asks here, so a finding of the lab is one edit.
// Pure code: no services, no clock of its own.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DeCheLan
{
    public enum GapPolicy { Allow, Warn, Forbid }

    public sealed class StartCheck
    {
        public bool Can;
        public string Hint;                             // Vietnamese, with names: what is missing, or what will happen
    }

    public static class MatchRules
    {
        // ================================================================== knobs
        // ---- lost players
        public static int DropGraceMs = 5000;           // a client that is offline this long while a match runs counts as lost
        public static int RemovedGraceMs = 4000;        // the game removed a player and no client says why: so long for a "left through the menu" to arrive
        // The extra save of the drop (slot x) is written by the game thread at a world step, like every autosave (84 of 84 times in the lab, 0.1 to 0.7 s), while the
        // lost player is still in the world: the game takes him out only after about 75 s. Its clock may be some seconds after the drop clock, which comes from the last reports.
        public static int DropSaveSlackMs = 5000;
        public static int DropSaveSafeMs = 10000;       // a game that takes the lost one out sooner than this (real time) may have done it before the extra save
        public static bool LeaveIsDrop = false;         // a player who closed the game through the client (or sits at the score screen) interrupts the match for the others
        public static bool HealWhenBack = true;         // the lost client comes back with its game still in the match and no game removed anybody: the interruption is taken back
        public static int PrepOfflineMs = 10000;        // a member that is offline this long during a start ends the start
        // ---- a match that cannot go on (0.3.14)
        public static int LostLimitMs = 30000;          // a player of the running match cannot be reached for this long: the match is cancelled, every game closed, the room prepared with the newest save
        public static int StandLostMs = 10000;          // the clock of every game stands this long while nobody paused: the games have lost each other (the game itself gives up after about 75 s)
        public static int StandOverMs = 1000;           // the clocks are this far beyond the place where they stood: the games have each other again
        public static int CancelRepeatMs = 5000;        // "cancel" again for a game of the cancelled match that is still open
        public static int CutSaveMs = 4000;             // a PC that is cut off from everybody: so long between its own save and the end of its game

        /// <summary>Clients from 0.3.14 on close their game when the room host cancels the match; older ones do not know that message.</summary>
        public static bool Cancels(string app) { return StatsRules.Trusted(app); }

        // ---- player numbers
        public static GapPolicy Gaps = GapPolicy.Warn;  // numbers of a save that are not 1..n without a hole (1 and 3): allowed, allowed with a warning, or refused
        public static bool HostCreatesNewMatch = true;  // new match: the room host creates the session, the others join by seat
        // Load: the join order is the order of the player numbers in the save (lowest creates the session); the driver puts every game
        // on its own number (GameLaunch.LoadWorldPlayer), so a hole in the numbers changes nothing for the order.

        // ---- time limits of a start
        public static int StepLimitMs = 60000;          // no progress of the member whose turn it is
        public static int StepHardLimitMs = 150000;     // however much "progress" its phase shows
        public static int JoinTries = 2;                // one more try per member
        public static int JoinRepeatMs = 10000;         // "join" is sent again while the member still waits for its turn
        public static int FileLimitMs = 60000;          // a save does not arrive
        public static int FileRepeatMs = 8000;
        public static int ReadyRoundMs = 15000;         // Load: ready + start are pressed again after this
        public static int ReadyRounds = 3;
        public static int GoneWaitMs = 7000;           // a game is gone before the match: so long the creator, who is on his way out, may take (measured: 5 s)
        public static int StartDelayMs = 2000;          // between "ready" and "start"
        public static int LoadLimitMs = 120000;         // from the first game that loads to everybody in the match
        public static int LobbyLimitMs = 30 * 60000;    // new match: everybody sits in the game's lobby and nothing starts
        public static int JoinRoomLimitMs = 20000;      // entering a room

        // ---- saves
        public static int SaveSlots = SaveLimits.PerMatch;
        public static int SaveIntervalMs = 30000;

        // ================================================================== small helpers
        public static string PlanKey(MatchPlan p)
        {
            if (p == null || p.MatchId == null) return null;
            return p.MatchId + ":" + p.Attempt.ToString(CultureInfo.InvariantCulture);
        }

        public static string SessionName(string matchId, int attempt)
        {
            return "DCL-" + matchId + "-" + attempt.ToString("00", CultureInfo.InvariantCulture);
        }

        static List<Member> BySeat(RoomState room)
        {
            List<Member> l = new List<Member>(room.Members);
            l.Sort(delegate(Member a, Member b) { return a.Seat.CompareTo(b.Seat); });
            return l;
        }

        // ================================================================== player numbers
        /// <summary>Colour of a seat: left column (team 1) 1..4, right column (team 2) 5..8, from the top.</summary>
        public static int ColourOfSeat(int seat) { return seat < 1 || seat > 8 ? 0 : seat % 2 == 1 ? (seat + 1) / 2 : 4 + seat / 2; }

        /// <summary>The players of a save as two sides, each sorted by colour, the one with the lowest colour first. Somebody without allies is a side of his own. False = not exactly two sides.</summary>
        public static bool Sides(MatchRecord rec, out List<SavePlayer> a, out List<SavePlayer> b)
        {
            List<SavePlayer> l = rec == null || rec.Players == null ? new List<SavePlayer>() : new List<SavePlayer>(rec.Players);
            l.Sort(delegate(SavePlayer x, SavePlayer y) { int c = x.Color.CompareTo(y.Color); return c != 0 ? c : x.Number.CompareTo(y.Number); });
            List<SavePlayer> one = a = new List<SavePlayer>(), two = b = new List<SavePlayer>();
            if (l.Count < 2 || l.Exists(delegate(SavePlayer p) { return p.Color < 1 || p.Color > 8; })) return false;
            foreach (SavePlayer p in l) if (p == l[0] || (p.Team > 0 && p.Team == l[0].Team)) one.Add(p); else two.Add(p);
            return two.Count > 0 && (two.Count == 1 || two.TrueForAll(delegate(SavePlayer p) { return p.Team > 0 && p.Team == two[0].Team; }));
        }

        /// <summary>Where the players of a save are shown in the room: seat 1..8 -> player. By colour (left 1..4, right 5..8) ; in older matches with other colours side by side, by the number in the save when that is not possible. Null = players not known.</summary>
        public static SavePlayer[] SavePlaces(MatchRecord rec)
        {
            if (rec == null || rec.Players == null || rec.Players.Count == 0) return null;
            int[] used = new int[9]; List<SavePlayer> a, b; SavePlayer[] at = new SavePlayer[9]; bool distinct = true;
            foreach (SavePlayer p in rec.Players) { if (p.Color < 1 || p.Color > 8) distinct = false; else if (++used[p.Color] > 1) distinct = false; }
            bool sides = Sides(rec, out a, out b), own = distinct && (!sides || (a.TrueForAll(delegate(SavePlayer p) { return p.Color < 5; }) && b.TrueForAll(delegate(SavePlayer p) { return p.Color > 4; })));
            if (own) { foreach (SavePlayer p in rec.Players) for (int s = 1; s <= 8; s++) if (ColourOfSeat(s) == p.Color) at[s] = p; return at; }
            if (!sides || a.Count > 4 || b.Count > 4) { foreach (SavePlayer p in rec.Players) if (p.Number >= 1 && p.Number <= 8) at[p.Number] = p; return at; }
            for (int i = 0; i < a.Count; i++) at[2 * i + 1] = a[i];
            for (int i = 0; i < b.Count; i++) at[2 * i + 2] = b[i];
            return at;
        }

        /// <summary>The number people know a player of a save by: his colour, as in the game. The number inside the save when the colours are not known or shared.</summary>
        public static int ShownNumber(MatchRecord rec, int number)
        {
            int c = 0;
            if (rec != null) foreach (SavePlayer p in rec.Players)
                { if (p.Color < 1 || p.Color > 8 || rec.Players.Exists(delegate(SavePlayer q) { return q != p && q.Color == p.Color; })) return number; if (p.Number == number) c = p.Color; }
            return c > 0 ? c : number;
        }

        /// <summary>Two people with the same number share one civilisation in this game. So either every client chooses its colour or none does.</summary>
        public static bool ChoosesColours(RoomState room)
        {
            for (int i = 0; i < room.Members.Count; i++) if (string.IsNullOrEmpty(room.Members[i].Status.App)) return false;
            return room.Members.Count > 0;
        }

        /// <summary>Order in which the games enter the session. [0] creates it.</summary>
        public static List<string> JoinOrder(RoomState room, MatchMode mode)
        {
            List<Member> l = BySeat(room);
            List<string> order = new List<string>();
            if (mode == MatchMode.Load)
            {
                l.Sort(delegate(Member a, Member b)
                {
                    int c = a.SavePlayer.CompareTo(b.SavePlayer);
                    return c != 0 ? c : a.Seat.CompareTo(b.Seat);
                });
                for (int i = 0; i < l.Count; i++) order.Add(l[i].Id);
                return order;
            }
            l.Sort(delegate(Member a, Member b) { return ColourOfSeat(a.Seat).CompareTo(ColourOfSeat(b.Seat)); });        // team 1 from the top, then team 2: the rows of the game's lobby in the order of the colours
            if (HostCreatesNewMatch)
                for (int i = 0; i < l.Count; i++) if (l[i].Id == room.HostId) order.Add(l[i].Id);
            for (int i = 0; i < l.Count; i++) if (!order.Contains(l[i].Id)) order.Add(l[i].Id);
            return order;
        }

        /// <summary>Numbers of the human players of a save, ascending; empty when nobody knows.</summary>
        public static List<int> SaveNumbers(SaveInfo save)
        {
            List<int> n = new List<int>();
            if (save == null || save.Match == null) return n;
            for (int i = 0; i < save.Match.Players.Count; i++)
            {
                int k = save.Match.Players[i].Number;
                if (k >= 1 && k <= 8 && !n.Contains(k)) n.Add(k);
            }
            n.Sort();
            return n;
        }

        public static bool HasGap(List<int> numbers)
        {
            for (int i = 0; i < numbers.Count; i++) if (numbers[i] != i + 1) return true;
            return false;
        }

        internal static SavePlayer PlayerOf(MatchRecord rec, int number)
        {
            if (rec == null) return null;
            for (int i = 0; i < rec.Players.Count; i++) if (rec.Players[i].Number == number) return rec.Players[i];
            return null;
        }

        /// <summary>A save was chosen: numbers from before do not count.</summary>
        public static void AssignAnew(RoomState room) { foreach (Member m in room.Members) m.SavePlayer = 0; AssignPlayers(room); }

        /// <summary>Gives every member without a number the one it had in the save: by member id, then by nickname. What the host arranged stays, but somebody who was not in the match gives the place back to its owner.</summary>
        public static void AssignPlayers(RoomState room)
        {
            if (room == null || room.Save == null || room.Save.Match == null) return;
            MatchRecord rec = room.Save.Match;
            List<int> numbers = SaveNumbers(room.Save);
            List<int> used = new List<int>();
            // 1. those of the match: what they have (the host may have exchanged them), else the own number, else that of the one who has it
            for (int i = 0; i < room.Members.Count; i++)
            {
                Member m = room.Members[i];
                if (!HasId(rec, m.Id)) continue;
                if (m.SavePlayer != 0 && numbers.Contains(m.SavePlayer) && !used.Contains(m.SavePlayer)) used.Add(m.SavePlayer); else m.SavePlayer = 0;
            }
            for (int i = 0; i < room.Members.Count; i++)
            {
                Member m = room.Members[i];
                if (m.SavePlayer != 0) continue;
                for (int p = 0; p < rec.Players.Count; p++)
                    if (rec.Players[p].MemberId != null && rec.Players[p].MemberId == m.Id && !used.Contains(rec.Players[p].Number))
                    { m.SavePlayer = rec.Players[p].Number; used.Add(m.SavePlayer); break; }
            }
            for (int i = 0; i < room.Members.Count; i++)
            {
                Member m = room.Members[i];
                if (m.SavePlayer != 0 || !HasId(rec, m.Id)) continue;
                for (int p = 0; p < rec.Players.Count && m.SavePlayer == 0; p++)
                    if (!used.Contains(rec.Players[p].Number) && IdTaken(room, rec.Players[p].MemberId)) { m.SavePlayer = rec.Players[p].Number; used.Add(m.SavePlayer); }
            }
            // 2. numbers of the others that were set by hand stay when valid and free
            for (int i = 0; i < room.Members.Count; i++)
            {
                Member m = room.Members[i];
                if (HasId(rec, m.Id)) continue;
                if (m.SavePlayer != 0 && numbers.Contains(m.SavePlayer) && !used.Contains(m.SavePlayer)) used.Add(m.SavePlayer);
                else m.SavePlayer = 0;
            }
            // 3. by nickname
            for (int i = 0; i < room.Members.Count; i++)
            {
                Member m = room.Members[i];
                if (m.SavePlayer != 0) continue;
                for (int p = 0; p < rec.Players.Count; p++)
                {
                    SavePlayer sp = rec.Players[p];
                    if (used.Contains(sp.Number) || IdTaken(room, sp.MemberId)) continue;
                    if (string.Equals((sp.Nickname ?? "").Trim(), (m.Nickname ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                    { m.SavePlayer = sp.Number; used.Add(sp.Number); break; }
                }
            }
            // 4. as many people as players and one of each left over: his place
            List<Member> left = room.Members.FindAll(delegate(Member m) { return m.SavePlayer == 0; });
            List<int> free = numbers.FindAll(delegate(int n) { return !used.Contains(n); });
            if (left.Count == 1 && free.Count == 1 && room.Members.Count == numbers.Count) left[0].SavePlayer = free[0];
        }

        static bool HasId(MatchRecord rec, string id)
        {
            for (int p = 0; p < rec.Players.Count; p++) if (rec.Players[p].MemberId != null && rec.Players[p].MemberId == id) return true;
            return false;
        }

        static bool IdTaken(RoomState room, string id)
        {
            if (id == null) return false;
            return CoreUtil.FindMember(room, id) != null;
        }

        /// <summary>Who plays which number, from what every game reports. Falls back to the plan when a game says nothing usable.</summary>
        public static MatchRecord BuildRecord(RoomState room, MatchRecord old, DateTime nowUtc, out string doubt)
        {
            doubt = null;
            MatchPlan plan = room.Plan;
            MatchRecord rec = new MatchRecord();
            rec.MatchId = plan.MatchId;
            rec.RoomName = room.RoomName;
            rec.DataGroup = room.DataGroup;
            rec.Attempt = plan.Attempt;
            rec.DroppedAtMs = 0;
            rec.StartedUtc = (old != null && old.MatchId == plan.MatchId && old.StartedUtc.Ticks > 0) ? old.StartedUtc : (plan.StartedUtc.Ticks > 0 ? plan.StartedUtc : nowUtc);
            List<int> used = new List<int>();
            bool reportedOk = true;
            int[] reported = new int[plan.Order.Count];
            for (int i = 0; i < plan.Order.Count; i++)
            {
                Member m = CoreUtil.FindMember(room, plan.Order[i]);
                int n = m == null ? 0 : m.Status.WorldPlayer;
                if (n < 1 || n > 8 || used.Contains(n)) reportedOk = false;
                else used.Add(n);
                reported[i] = n;
            }
            for (int i = 0; i < plan.Order.Count; i++)
            {
                Member m = CoreUtil.FindMember(room, plan.Order[i]);
                int planned = plan.Mode == MatchMode.Load && m != null && m.SavePlayer > 0 ? m.SavePlayer : i + 1;
                SavePlayer sp = new SavePlayer();
                sp.MemberId = plan.Order[i];
                sp.Nickname = m == null ? null : m.Nickname;
                sp.Number = reportedOk ? reported[i] : planned;
                if (reportedOk && plan.Mode == MatchMode.Load && reported[i] != planned)
                    doubt = (doubt == null ? "" : doubt + "; ") + CoreUtil.Name(m) + ": game báo số " + reported[i] + ", bản lưu xếp số " + planned;
                SavePlayer before = old != null && old.MatchId == plan.MatchId ? PlayerOf(old, sp.Number) : null;
                if (before != null) { sp.Civ = before.Civ; sp.Color = before.Color; sp.Team = before.Team; }
                rec.Players.Add(sp);
            }
            if (!reportedOk) doubt = "game chưa báo đủ số người chơi, tạm lấy theo thứ tự vào trận";
            rec.Players.Sort(delegate(SavePlayer a, SavePlayer b) { return a.Number.CompareTo(b.Number); });
            return rec;
        }

        /// <summary>Who has which colour, civilisation and side, for the players to remember when they go on with a match. True = something was new.</summary>
        public static bool AddLooks(MatchRecord rec, MatchStats m)
        {
            if (rec == null || m == null || rec.MatchId != m.MatchId || rec.Players == null || m.Players == null) return false;
            bool news = false;
            foreach (SavePlayer p in rec.Players)
                foreach (PlayerStats x in m.Players)
                {
                    if (x.Number != p.Number || x.Civ == 0) continue;
                    string civ = StatsRules.CivName(x.Civ);
                    if (p.Civ == civ && p.Color == x.Color && p.Team == x.Team) continue;
                    p.Civ = civ; p.Color = x.Color; p.Team = x.Team; news = true;
                }
            return news;
        }

        // ================================================================== lost players
        /// <summary>Match clock that separates "world with everybody" from "world after somebody was lost".</summary>
        public static int DropClock(RoomState room, ICollection<string> lost)
        {
            int removed = 0, min = 0, lostClock = 0;
            MatchPlan plan = room.Plan;
            for (int i = 0; i < room.Members.Count; i++)
            {
                Member m = room.Members[i];
                if (plan != null && !plan.Order.Contains(m.Id)) continue;
                if (lost != null && lost.Contains(m.Id)) { if (m.Status.WorldTimeMs > lostClock) lostClock = m.Status.WorldTimeMs; continue; }
                if (!m.Online) continue;
                if (CoreUtil.IsInMatch(m.Status.Game) && m.Status.DropAtMs > 0 && (removed == 0 || m.Status.DropAtMs < removed)) removed = m.Status.DropAtMs;      // the game itself said when
                if (CoreUtil.IsInMatch(m.Status.Game) && m.Status.WorldTimeMs > 0 && (min == 0 || m.Status.WorldTimeMs < min)) min = m.Status.WorldTimeMs;
            }
            if (removed > 0) return removed;
            if (min > 0) return min;                    // the world stands still while the game waits for the lost player, so this is the last common step
            return lostClock > 0 ? lostClock : 1;       // never 0: 0 means "nobody was lost"
        }

        /// <summary>May this save be offered for continuing with everybody?</summary>
        public static bool Offer(SaveInfo s, MatchRecord rec)
        {
            return s != null && MatchRecord.Allows(rec, s);
        }

        /// <summary>"Newest" as in the contract: highest attempt, then highest match clock. &gt; 0 when a is newer.</summary>
        public static int CompareNewest(SaveInfo a, SaveInfo b)
        {
            if (a.Attempt != b.Attempt) return a.Attempt.CompareTo(b.Attempt);
            return a.WorldTimeMs.CompareTo(b.WorldTimeMs);
        }

        public sealed class ResumeChoice
        {
            public SaveInfo Save;                       // null = nothing to continue from
            public string HolderId;                     // member that has the file
            public bool Local;
        }

        /// <summary>Newest save of the room's match that is valid on any online member. A local copy wins a tie.</summary>
        public static ResumeChoice ChooseResume(RoomState room, string myId, IList<SaveInfo> localSaves, MatchRecord rec)
        {
            ResumeChoice best = new ResumeChoice();
            if (room == null || room.Plan == null) return best;
            string matchId = room.Plan.MatchId;
            if (localSaves != null)
                for (int i = 0; i < localSaves.Count; i++)
                {
                    SaveInfo s = localSaves[i];
                    if (s.MatchId != matchId || !Offer(s, rec)) continue;
                    if (best.Save == null || CompareNewest(s, best.Save) > 0) { best.Save = s; best.HolderId = myId; best.Local = true; }
                }
            for (int m = 0; m < room.Members.Count; m++)
            {
                Member mem = room.Members[m];
                if (!mem.Online || mem.Id == myId) continue;
                for (int i = 0; i < mem.Status.Saves.Count; i++)
                {
                    SaveInfo s = mem.Status.Saves[i];
                    if (s.MatchId != matchId || !Offer(s, rec)) continue;
                    if (best.Save == null || CompareNewest(s, best.Save) > 0) { best.Save = s; best.HolderId = mem.Id; best.Local = false; }
                }
            }
            return best;
        }

        // ================================================================== may the match start?
        public static StartCheck Evaluate(RoomState room, string myId)
        {
            StartCheck c = new StartCheck();
            if (room == null) { c.Hint = ""; return c; }
            bool host = room.HostId == myId;
            string hostName = CoreUtil.NameOf(room, room.HostId);
            if (room.Phase == RoomPhase.Preparing) { c.Hint = string.IsNullOrEmpty(room.PhaseNote) ? "Đang chuẩn bị vào trận…" : room.PhaseNote; return c; }
            if (room.Phase == RoomPhase.Playing) { c.Hint = string.IsNullOrEmpty(room.PhaseNote) ? "Trận đang diễn ra." : room.PhaseNote; return c; }

            List<Member> members = BySeat(room);
            if (members.Count == 0) { c.Hint = ""; return c; }

            List<string> names = new List<string>();
            for (int i = 0; i < members.Count; i++) if (!members[i].Online) names.Add(CoreUtil.Name(members[i]));
            if (names.Count > 0)
            {
                c.Hint = "Đang chờ " + CoreUtil.Names(names) + " kết nối lại." + (host ? " Nếu không chờ nữa, chủ phòng có thể mời ra khỏi phòng." : "");
                return c;
            }

            for (int i = 0; i < members.Count; i++)
                if (!members[i].Status.SetupOk)
                {
                    string why = members[i].Status.SetupProblem;
                    c.Hint = "Máy của " + CoreUtil.Name(members[i]) + " chưa chơi được" + (string.IsNullOrEmpty(why) ? ". Mở phần Cài đặt trên máy đó để xem thiếu gì." : ": " + why);
                    return c;
                }

            if (string.IsNullOrEmpty(room.DataGroup)) { c.Hint = "Chủ phòng chưa chọn bản dữ liệu game cho phòng."; return c; }
            for (int i = 0; i < members.Count; i++)
                if (!members[i].Status.DataGroups.Contains(room.DataGroup))
                {
                    List<string> has = new List<string>();
                    for (int g = 0; g < members[i].Status.DataGroups.Count; g++) has.Add(CoreUtil.GroupName(members[i].Status.DataGroups[g]));
                    c.Hint = "Máy của " + CoreUtil.Name(members[i]) + " không có " + CoreUtil.GroupName(room.DataGroup) + " mà phòng đang dùng"
                        + (has.Count > 0 ? " (máy đó có: " + CoreUtil.Names(has) + ")" : "")
                        + ". Chủ phòng đổi bản dữ liệu, hoặc " + CoreUtil.Name(members[i]) + " chọn thư mục game khác.";
                    return c;
                }

            string warn = null;
            if (room.Mode == MatchMode.Load)
            {
                if (members.Count == 1) { c.Hint = "Chơi tiếp từ bản lưu cần ít nhất 2 người trong phòng."; return c; }
                if (room.Save == null) { c.Hint = "Chủ phòng chưa chọn bản lưu để chơi tiếp."; return c; }
                List<int> numbers = SaveNumbers(room.Save);
                bool known = numbers.Count > 0;
                names.Clear();
                for (int i = 0; i < members.Count; i++)
                    if (members[i].SavePlayer < 1 || members[i].SavePlayer > 8) names.Add(CoreUtil.Name(members[i]));
                if (names.Count > 0)
                {
                    if (known && members.Count > numbers.Count)
                        c.Hint = "Bản lưu chỉ có " + numbers.Count + " người chơi mà phòng có " + members.Count + " người. " + CoreUtil.Names(names) + " không có trong trận đã lưu.";
                    else
                        c.Hint = "Chưa xếp " + CoreUtil.Names(names) + " vào vị trí nào của bản lưu. Chủ phòng kéo " + (names.Count == 1 ? "người đó" : "từng người") + " vào chỗ của quân muốn cầm.";
                    return c;
                }
                for (int i = 0; i < members.Count; i++)
                    for (int j = i + 1; j < members.Count; j++)
                        if (members[i].SavePlayer == members[j].SavePlayer)
                        {
                            c.Hint = CoreUtil.Name(members[i]) + " và " + CoreUtil.Name(members[j]) + " đang cùng giữ số " + members[i].SavePlayer + ". Mỗi người phải giữ một số khác nhau.";
                            return c;
                        }
                if (known)
                {
                    for (int i = 0; i < members.Count; i++)
                        if (!numbers.Contains(members[i].SavePlayer))
                        {
                            c.Hint = CoreUtil.Name(members[i]) + " đang giữ số " + members[i].SavePlayer + " nhưng bản lưu không có người chơi số đó.";
                            return c;
                        }
                    names.Clear();
                    for (int n = 0; n < numbers.Count; n++)
                    {
                        bool taken = false;
                        for (int i = 0; i < members.Count; i++) if (members[i].SavePlayer == numbers[n]) taken = true;
                        if (taken) continue;
                        SavePlayer sp = PlayerOf(room.Save.Match, numbers[n]);
                        names.Add(sp != null && !string.IsNullOrEmpty(sp.Nickname) ? sp.Nickname + " (số " + ShownNumber(room.Save.Match, numbers[n]) + ")" : "người chơi số " + numbers[n]);
                    }
                    if (names.Count > 0)
                    {
                        c.Hint = "Chưa đủ người của trận đã lưu: còn thiếu " + CoreUtil.Names(names) + ". Chờ họ vào phòng rồi mới chơi tiếp được.";
                        return c;
                    }
                }
                else warn = "Không rõ ai giữ số nào trong bản lưu này, chủ phòng nhớ kéo từng người vào đúng chỗ.";
                List<int> mine = new List<int>();
                for (int i = 0; i < members.Count; i++) mine.Add(members[i].SavePlayer);
                mine.Sort();
                if (HasGap(mine))
                {
                    if (Gaps == GapPolicy.Forbid) { c.Hint = "Số người chơi trong bản lưu không liền nhau (" + Join(mine) + ") nên chưa chơi tiếp được bản lưu này."; return c; }
                    if (Gaps == GapPolicy.Warn) warn = "Số người chơi không liền nhau (" + Join(mine) + "): kiểu này chưa được thử nhiều, nếu vào trận bị lỗi hãy chọn bản lưu khác.";
                }
            }

            c.Can = host;
            if (!host) c.Hint = "Chờ " + hostName + " bấm Bắt đầu.";
            else if (room.Mode == MatchMode.Load)
                c.Hint = "Bấm Bắt đầu để cả phòng chơi tiếp từ phút " + CoreUtil.Clock(room.Save.WorldTimeMs) + ". Vào trận game tự tạm dừng, ai bấm F3 thì tất cả chơi tiếp.";
            else if (members.Count == 1)
                c.Hint = "Phòng mới có mình bạn, vẫn vào được để thử game.";
            else
                c.Hint = "Bấm Bắt đầu: game mở trên máy của cả " + members.Count + " người và tự vào chung một phòng trong game. Chọn quân và bản đồ ở đó.";
            if (warn != null) c.Hint = c.Hint + " " + warn;
            return c;
        }

        static string Join(List<int> n)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < n.Count; i++) { if (i > 0) sb.Append(", "); sb.Append(n[i].ToString(CultureInfo.InvariantCulture)); }
            return sb.ToString();
        }
    }
}
