// AppController.Stats.cs : the numbers of the last match. Taken from the own game; the game that stayed longest in the match knows the end,
// so every client hands its numbers to the room when its game is over. Kept in <profile>\stats\<matchId>.json.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DeCheLan
{
    public sealed partial class AppController
    {
        MatchStats _stats, _statsSeen; bool _statsNew; int _statsShow;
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
                if (m.Final) { if (TakeEnd(m) && _room != null) _rooms.Send(null, "stats", CoreJson.Write(_stats)); }
                else if (!SameMatch(m) || (!_stats.Final && m.TimeMs >= _stats.TimeMs)) _stats = m = WithIds(m);
            }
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

        /// <summary>The first who lost, resigned or quit ends the match for the statistics of everybody. Two at the same time: the earlier one, so that all PCs show the same.</summary>
        bool TakeEnd(MatchStats m)
        {
            if (_room != null && _room.Phase == RoomPhase.Interrupted) return false;        // somebody was lost: that match is to be continued
            if (SameMatch(m) && _stats.Final && !StatsRules.Earlier(m, _stats)) return false;
            if (!SameMatch(m) || !_stats.Final) _statsNew = true;       // opens as soon as the own game is left
            _stats = m = WithIds(m);
            StoreStats(m);
            _log.Write("stats: the match " + m.MatchId + " is over at " + m.TimeMs + " ms");
            return true;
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
            if (TakeEnd(m)) _rooms.Send(null, "stats", CoreJson.Write(_stats));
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

        /// <summary>The running match of the room has had its first loser.</summary>
        bool MatchOver { get { return _stats != null && _stats.Final && _room != null && _room.Plan != null && _room.Plan.MatchId == _stats.MatchId && _room.Plan.Attempt == _stats.Attempt; } }

        void OnRoomStats(RoomMessage msg)
        {
            MatchStats m = null;
            try { m = CoreJson.Read<MatchStats>(msg.Body); } catch { }
            if (!StatsRules.Valid(m)) { _log.Write("stats: unreadable numbers from " + msg.FromId); return; }
            if (msg.FromId == _myId || (CoreUtil.IsInMatch(_game.Phase) && !m.Final)) return;
            MatchPlan plan = _room.Plan;
            if (plan == null || plan.MatchId != m.MatchId || plan.Attempt != m.Attempt) return;
            if (m.Final) { if (TakeEnd(m) && _brain != null) HostStep(); return; }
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
