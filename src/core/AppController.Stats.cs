// AppController.Stats.cs : the numbers of the last match. Taken from the own game; the game that stayed longest in the match knows the end,
// so every client hands its numbers to the room when its game is over. Kept in <profile>\stats\<matchId>.json.
// The END of a match (who lost) is read from the own game as long as that game is in the match: every game holds the result of every player.
// What another PC says about the end only counts for a PC that has no game in the match, or when the own game agrees (OwnEnd, EndStep).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DeCheLan
{
    public sealed partial class AppController
    {
        MatchStats _stats, _statsSeen; bool _statsNew; int _statsShow;
        int _endFrom = StatsRules.EndOld;               // who told the end that _stats holds: StatsRules.EndOwn, EndTold, EndOld
        MatchStats _claim; string _claimFrom; int _claimSrc, _claimClock; DateTime _claimAt;        // an end told by another PC while the own game is in the match and shows none
        readonly List<int> _outPast = new List<int>(); string _outKey;      // players whose loss ends nothing: out when the match was loaded, or gave up while somebody was being lost
        DateTime _removedAt = DateTime.MinValue;        // when the own game last took a player out of the match
        readonly Dictionary<string, string> _apps = new Dictionary<string, string>();      // version of the client of every member seen, also after he left the room
        string _alone;                                  // match id when we are the only person in it (perhaps with computer players): not for the history

        string StatsDir { get { string p = _settingsStore.ProfileDir; return p == null ? null : Path.Combine(p, "stats"); } }

        /// <summary>Nobody gets to see the numbers of a match that still runs, or that stands still and will be continued.</summary>
        bool StatsVisible()
        {
            MatchStats m = _stats; RoomState r = _room;         // also called from the thread that sends to the page of the group
            return m != null && !CoreUtil.IsInMatch(_game.Phase) && _game.Phase != GamePhase.Loading
                && (r == null || (r.Phase != RoomPhase.Interrupted && r.Phase != RoomPhase.Preparing
                    && !(!m.Final && r.Mode == MatchMode.Load && r.Save != null && r.Save.MatchId == m.MatchId)));
        }

        void PublishStats(AppState s)
        {
            s.Site = _site;
            if (!StatsVisible()) return;
            if (_statsNew) { _statsNew = false; _statsShow++; if (_stats.Final && _siteTimer != null) _siteTimer.Change(15000, 600000); }     // an earlier end may still come from another PC
            s.Stats = _stats; s.StatsShow = _statsShow;         // not copied: nobody changes it
        }

        /// <summary>From OnGame, after a phase change was noticed.</summary>
        void OnStats(GamePhase before, GamePhase now)
        {
            IGameStats d = _driver as IGameStats;
            MatchStats m = d == null ? null : d.Stats;
            if (m != null && m != _statsSeen)
            {
                _statsSeen = m;
                if (m.Final) { if (TakeEnd(m, StatsRules.EndOwn) && _room != null) _rooms.Send(null, "stats", CoreJson.Write(_stats)); }
                else if (!SameMatch(m) || (!_stats.Final && m.TimeMs >= _stats.TimeMs)) _stats = m = WithIds(m);
            }
            if (m != null && !m.Final) OwnEnd(m);
            if (m != null && !m.Final && CoreUtil.IsInMatch(now) && MatchRules.AddLooks(_record, m))        // written down early: nothing else is left when the PC dies
            {
                try { _store.WriteMatch(_record); } catch (Exception e) { _log.Write("match: record not stored: " + e.Message); }
            }
            if (m == null || (SameMatch(m) && _stats.Final) || !CoreUtil.IsInMatch(before) || CoreUtil.IsInMatch(now) || m.TimeMs < 60000) return;
            _log.Write("stats: match " + m.MatchId + " up to " + m.TimeMs + " ms, " + m.Players.Count + " players");
            _statsNew = true;
            if (SameMatch(m)) _stats = m = WithIds(m);
            StoreStats(m);
            if (_room != null) _rooms.Send(null, "stats", CoreJson.Write(m));
        }

        readonly Dictionary<string, MatchStats> _looks = new Dictionary<string, MatchStats>();      // null = no numbers of that match here

        /// <summary>Matches from before 0.3.2 have no colours in their record, but mostly in their numbers.</summary>
        void AddLooks(MatchRecord rec)
        {
            if (rec == null || rec.MatchId == null || rec.Players.TrueForAll(delegate(SavePlayer p) { return p.Color > 0; })) return;
            MatchStats m;
            if (_stats != null && _stats.MatchId == rec.MatchId) m = _stats;
            else if (!_looks.TryGetValue(rec.MatchId, out m))
                _looks[rec.MatchId] = m = LoadStats(rec.MatchId);
            MatchRules.AddLooks(rec, m);
        }

        bool SameMatch(MatchStats m) { return _stats != null && _stats.MatchId == m.MatchId && _stats.Attempt == m.Attempt; }

        /// <summary>The own game shows that somebody has lost or resigned (the result of every player is in every game of the match, FACTS "Lost player, resign and ping"):
        /// the match is over, whether his own client says so or not. Looked at with every reading of the numbers and by the timer, because an end sometimes has to wait.</summary>
        void OwnEnd(MatchStats m)
        {
            if (!InOwnMatch() || m.MatchId != _room.Plan.MatchId || m.Attempt != _room.Plan.Attempt) return;
            string key = MatchRules.PlanKey(_room.Plan);
            if (_outKey != key)
            {
                _outKey = key; _outPast.Clear();
                if (_room.Plan.Mode == MatchMode.Load) foreach (PlayerStats p in m.Players) if (p.Result == 2) _outPast.Add(p.Number);     // he was out already when the match was saved
            }
            if (SameMatch(m) && _stats.Final && _endFrom == StatsRules.EndOwn) return;
            List<int> not = new List<int>(_outPast);
            if (_record != null && _record.MatchId == m.MatchId)        // a beaten computer player ends nothing: only the people of the match are in the record
                foreach (PlayerStats p in m.Players) if (MatchRules.PlayerOf(_record, p.Number) == null) not.Add(p.Number);
            int loser = StatsRules.Loser(m, not);
            if (loser == 0) return;
            if (_room.Phase == RoomPhase.Interrupted)
            {
                // gave up while somebody was lost: that match is continued from a save or cancelled, it ends nothing (also not when the others play on)
                foreach (PlayerStats p in m.Players) if (p.Result == 2 && !_outPast.Contains(p.Number)) _outPast.Add(p.Number);
                return;
            }
            if (_game.DropAtMs > 0 || StandMs(_clock.UtcNow) >= LagStandMs) return;         // maybe somebody is being lost right now: the room knows in a moment
            _log.Write("stats: the own game shows that player " + loser + " is out at " + m.TimeMs + " ms");
            if (TakeEnd(StatsRules.End(m, loser, true), StatsRules.EndOwn)) _rooms.Send(null, "stats", CoreJson.Write(_stats));
        }

        /// <summary>The first who lost, resigned or quit ends the match for the statistics of everybody. from = who says so (StatsRules.EndOwn ...). The same end from two
        /// sides: the earlier table, so that all PCs show the same. Another end: only from a better source than the one we have. True = something is new for the others.</summary>
        bool TakeEnd(MatchStats m, int from)
        {
            if (_room != null && _room.Phase == RoomPhase.Interrupted) return false;        // somebody was lost: that match is to be continued
            if (SameMatch(m) && _stats.Final)
            {
                if (StatsRules.SameResults(m, _stats))
                {
                    bool surer = from < _endFrom;
                    if (surer) _endFrom = from;
                    if (!StatsRules.Earlier(m, _stats)) return surer;
                }
                else if (from >= _endFrom) { _log.Write("stats: another end of " + m.MatchId + " from source " + from + " is not taken, ours is from " + _endFrom); return false; }
                else _endFrom = from;
            }
            else { _statsNew = true; _endFrom = from; }     // opens as soon as the own game is left
            _stats = m = WithIds(m);
            StoreStats(m);
            _log.Write("stats: the match " + m.MatchId + " is over at " + m.TimeMs + " ms (source " + from + ")");
            return true;
        }

        /// <summary>An end that another PC told while the own game was in the match. It counts when the own game says the same, when the one who told it has left the room
        /// in the middle of the match (that is giving up) or left the match while the own game took a player out, or when the own game is gone before it could tell.
        /// When the own game has gone on for some seconds of the match and shows nothing, it was no end.</summary>
        void EndStep(DateTime now)
        {
            OnStats(_game.Phase, _game.Phase);          // numbers the game has read meanwhile come without a signal
            if (_claim == null) return;
            MatchStats c = _claim; MatchPlan plan = _room == null ? null : _room.Plan;
            if (plan == null || plan.MatchId != c.MatchId || plan.Attempt != c.Attempt || _room.Phase == RoomPhase.Interrupted) { _claim = null; return; }
            int from = -1;
            Member who = CoreUtil.FindMember(_room, _claimFrom);
            if (!InOwnMatch() || (SameMatch(c) && _stats.Final && _endFrom == StatsRules.EndOwn)) from = _claimSrc;
            else if (who == null) from = StatsRules.EndTold;
            else if (!CoreUtil.IsInMatch(who.Status.Game) && Math.Abs((_removedAt - _claimAt).TotalMilliseconds) <= StatsRules.ClaimNearMs) from = StatsRules.EndTold;
            else if (_game.WorldTimeMs - _claimClock >= StatsRules.ClaimClockMs)
            {
                _log.Write("stats: nobody is out in the own game " + (_game.WorldTimeMs - _claimClock) + " ms later, the end told by " + _claimFrom + " does not count");
                _claim = null; return;
            }
            if (from < 0) return;
            _claim = null;
            if (TakeEnd(c, from) && _brain != null) HostStep();
        }

        DateTime _clockMoved;

        /// <summary>"Rời phòng" in the middle of a match by own wish = lost, for his whole team. Not when somebody is missing or the match waits for somebody: that one can be continued.</summary>
        void GiveUp()
        {
            IGameStats d = _driver as IGameStats; MatchStats m = d == null ? null : d.Stats;
            if (_room == null || _room.Phase != RoomPhase.Playing || _room.Plan == null || !CoreUtil.IsInMatch(_game.Phase) || _game.DropAtMs > 0 || _game.WorldPlayer <= 0) return;
            if (m == null || m.Final || m.MatchId != _room.Plan.MatchId || m.Attempt != _room.Plan.Attempt) return;
            foreach (Member x in _room.Members) if (!x.Online && _room.Plan.Order.Contains(x.Id)) return;
            if (_game.Phase == GamePhase.Playing && (_clock.UtcNow - _clockMoved).TotalMilliseconds > 2500) { _log.Write("stats: the clock stands, leaving now ends nothing"); return; }
            m = StatsRules.End(m, _game.WorldPlayer, true);
            m.TimeMs = Math.Max(m.TimeMs, _game.WorldTimeMs);
            if (TakeEnd(m, StatsRules.EndOwn)) _rooms.Send(null, "stats", CoreJson.Write(_stats));
        }

        List<string> _onlineSeen = new List<string>();

        /// <summary>Host: who was out of the room for a moment when the match ended gets the end now.</summary>
        void TellEndAgain(bool first)
        {
            bool back = false; List<string> on = new List<string>();
            foreach (Member m in _room.Members) if (m.Online) { on.Add(m.Id); if (!first && !_onlineSeen.Contains(m.Id)) back = true; }
            _onlineSeen = on;
            if (back && _isHost && MatchOver) _rooms.Send(null, "stats", CoreJson.Write(_stats));
        }

        /// <summary>The running match of the room has had its first loser, as the own game or a client that only tells real ends says. What only an older client says
        /// (up to 0.3.12 a look at the score screen counted as "lost") is shown on a PC without a game in the match, but it does not end the match for the room.</summary>
        bool MatchOver { get { return _stats != null && _stats.Final && _endFrom <= StatsRules.EndTold && _room != null && _room.Plan != null && _room.Plan.MatchId == _stats.MatchId && _room.Plan.Attempt == _stats.Attempt; } }

        void OnRoomStats(RoomMessage msg)
        {
            MatchStats m = null;
            try { m = CoreJson.Read<MatchStats>(msg.Body); } catch { }
            if (!StatsRules.Valid(m)) { _log.Write("stats: unreadable numbers from " + msg.FromId); return; }
            if (msg.FromId == _myId || (CoreUtil.IsInMatch(_game.Phase) && !m.Final)) return;
            MatchPlan plan = _room.Plan;
            if (plan == null || plan.MatchId != m.MatchId || plan.Attempt != m.Attempt) return;
            if (m.Final)
            {
                string app; _apps.TryGetValue(msg.FromId ?? "", out app);
                int from = StatsRules.Trusted(app) ? StatsRules.EndTold : StatsRules.EndOld;
                _log.Write("stats: " + CoreUtil.NameOf(_room, msg.FromId) + " (" + (app ?? "?") + ") says that the match " + m.MatchId + " ended at " + m.TimeMs + " ms");
                if (InOwnMatch() && !(SameMatch(m) && _stats.Final && _endFrom == StatsRules.EndOwn))
                {
                    // the own game is in that match and shows no end: it knows better. Kept until it says the same, or says nothing for too long (EndStep)
                    if (_claim == null || _claim.MatchId != m.MatchId || _claim.Attempt != m.Attempt || from < _claimSrc || (from == _claimSrc && StatsRules.Earlier(m, _claim)))
                    { _claim = m; _claimFrom = msg.FromId; _claimSrc = from; _claimClock = _game.WorldTimeMs; _claimAt = _clock.UtcNow; }
                    return;
                }
                if (TakeEnd(m, from) && _brain != null) HostStep();
                return;
            }
            if (SameMatch(m) && (_stats.Final || _stats.TimeMs >= m.TimeMs)) return;      // ours go further
            _log.Write("stats: " + msg.FromId + " knows the match up to " + m.TimeMs + " ms");
            _stats = m;
            StoreStats(m);
        }

        void StoreStats(MatchStats m)
        {
            if (StatsDir == null || m.MatchId == null ||  m.MatchId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return;
            try
            {
                if (m.MatchId == _alone) m.Alone = true;
                Directory.CreateDirectory(StatsDir);
                File.WriteAllText(Path.Combine(StatsDir, m.MatchId + ".json"), CoreJson.Write(m), Encoding.UTF8);
                FileInfo[] all = StatsFiles();
                for (int i = 3000; i < all.Length; i++) all[i].Delete();
            }
            catch (Exception e) { _log.Write("stats: not stored: " + e.Message); }
        }

        FileInfo[] StatsFiles()                                 // newest first
        {
            if (StatsDir == null || !Directory.Exists(StatsDir)) return new FileInfo[0];
            FileInfo[] f = new DirectoryInfo(StatsDir).GetFiles("*.json");
            Array.Sort(f, delegate(FileInfo a, FileInfo b) { return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc); });
            return f;
        }

        MatchStats LoadStats(string matchId)                    // null = the newest there is
        {
            try
            {
                foreach (FileInfo f in StatsFiles())
                {
                    if (matchId != null && f.Name != matchId + ".json") continue;
                    MatchStats m = CoreJson.Read<MatchStats>(File.ReadAllText(f.FullName, Encoding.UTF8));
                    if (StatsRules.Valid(m)) return m;
                }
            }
            catch (Exception e) { _log.Write("stats: not read: " + e.Message); }
            return null;
        }
    }
}
