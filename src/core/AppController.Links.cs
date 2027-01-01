// AppController.Links.cs : measures the ways between all players of the room, and the detour over a third one when a pair is bad (LinkRules.cs).
using System;
using System.Collections.Generic;

namespace HLTPlay
{
    public sealed partial class AppController : IAppLinks
    {
        ILinkProbe _links; IPathService _path; DetourPlanner _detours;
        LinkReport _linkReport = new LinkReport(); DateTime _linkAt = DateTime.MinValue;
        bool _linksOn, _pathBusy, _pathMissing, _pathOld; string _linkSaid, _askSig, _answered; DetourAsk _ask; LinkDiary _netLog;

        public void UseLinks(ILinkProbe probe, IPathService path) { Post(delegate { _links = probe; _path = path; }); }

        void EndLinks()
        {
            if (_links != null) { try { _links.Dispose(); } catch (Exception e) { _log.Write("end: links " + e.Message); } }
            EndIp6();
            if (_path != null) { try { _path.Dispose(); } catch (Exception e) { _log.Write("end: path " + e.Message); } }
        }

        HashSet<string> _held = new HashSet<string>();      // keys of the detours this PC takes part in right now

        void LinkStep(DateTime now)
        {
            if (_links == null || (now - _linkAt).TotalMilliseconds < 1000) return;
            _linkAt = now; PathStep(); Ip6Step(now); if (_netLog == null) _netLog = new LinkDiary(_settingsStore.ProfileDir == null ? null : System.IO.Path.Combine(_settingsStore.ProfileDir, "net-log.txt"), _log.Write);
            if (_room == null || _myIp == null)
            {
                if (!_linksOn) return;
                _linksOn = false; _links.Stop(); _linkReport = new LinkReport(); _detours = null; _linkSaid = _askSig = _answered = null; _ask = null; _held.Clear(); if (_netLog != null) _netLog.Forget();
                if (_path != null) _path.Want(new Dictionary<string, string>(), false);
                return;
            }
            string me = LinkRules.Short(_myId); if (me == null) return;
            _linksOn = true; _links.Start(me, _myIp);

            Dictionary<string, Member> who = new Dictionary<string, Member>(); Dictionary<string, LinkReport> rep = new Dictionary<string, LinkReport>(); List<LinkPeer> peers = new List<LinkPeer>();
            foreach (Member m in _room.Members)
            {
                string id = LinkRules.Short(m.Id); LinkReport r = m.Status == null ? null : LinkReport.Read(m.Status.Links);
                if (id == null || id == me || !m.Online || r == null || r.Port == 0) continue;
                who[id] = m; rep[id] = r; peers.Add(new LinkPeer { Id = id, Ip = m.Ip, Port = r.Port });
            }
            _links.SetPeers(peers);

            // own part of the detours the host has chosen
            bool match = _room.Phase != RoomPhase.Waiting; HashSet<string> held = new HashSet<string>(); Dictionary<string, Member> all = new Dictionary<string, Member>();     // all = also who is away for the moment
            foreach (Member m in _room.Members) { string id = LinkRules.Short(m.Id); if (id != null && !string.IsNullOrEmpty(m.Ip)) all[id] = m; }
            bool may = _path != null && _path.Fits(_myIp), installed = may && _path.Installed, pass = false;
            Dictionary<string, string> routes = new Dictionary<string, string>(); List<string> over = new List<string>();
            foreach (Detour d in Detour.Read(_room.Via))
            {
                if (!may) break;
                if (d.State != Detour.Agreed) continue;
                string other = d.A == me ? d.B : d.B == me ? d.A : null;
                bool keep = match && _held.Contains(d.Key);     // in a match a way that is in use stays when an end loses the room for a moment: his game may still be there
                if (d.C == me && ((who.ContainsKey(d.A) && who.ContainsKey(d.B)) || (keep && all.ContainsKey(d.A) && all.ContainsKey(d.B)))) { pass = true; held.Add(d.Key); }
                if (keep && other != null && !who.ContainsKey(other) && all.ContainsKey(other) && who.ContainsKey(d.C) && rep[d.C].Path && rep[d.C].Forward) { routes[all[other].Ip] = who[d.C].Ip; held.Add(d.Key); continue; }
                if (other == null || !who.ContainsKey(other) || !who.ContainsKey(d.C)) continue;
                if (rep[d.C].Path && rep[d.C].Forward && rep[other].Path) { routes[who[other].Ip] = who[d.C].Ip; over.Add(other); held.Add(d.Key); }      // not before the one in the middle passes traffic on
            }
            _held = held; if (installed) _path.Want(routes, pass);

            LinkReport n = new LinkReport { Port = _links.Port, Path = installed, Forward = installed && pass && _path.Forwarding, Auto = installed && _set.AutoCarry, Net = _vlan != null && _vlan.Phase == VlanPhase.Ready && _vlan.Ip == _myIp && _vlan.Net != null ? _vlan.Net + Ip6Sign() : "" };
            foreach (LinkResult x in _links.Results())
            {
                if (!who.ContainsKey(x.Id)) continue;
                LinkReport.LinkLine old, l = new LinkReport.LinkLine { Ms = x.Ms, Loss = x.Loss, Way = over.Contains(x.Id) ? 'v' : Way(who[x.Id].Ip) };
                if (_linkReport.Lines.TryGetValue(x.Id, out old) && old.Way == l.Way) { l.Ms = LinkRules.Calm(old.Ms, l.Ms); if (Math.Abs(old.Loss - l.Loss) < 5) l.Loss = old.Loss; }
                n.Lines[x.Id] = l; if (l.Way == 'v' && Way(who[x.Id].Ip) == 'd') n.Free.Add(x.Id);     // ZeroTier has a way of its own to him by now
            }
            _linkReport = n;                            // goes out with the next status

            if (_isHost)
            {
                string via = null;
                if (may) { if (_detours == null) _detours = new DetourPlanner(); via = _detours.Step(_room, now, _log.Write); }
                PutVia(via);
            }
            else _detours = null;
            DetourAsk q = may ? LinkRules.AskFor(_room, _myId) : null; if (q != null && q.Key == _answered) q = null;
            if (_answered != null && !Detour.Read(_room.Via).Exists(delegate(Detour d) { return d.Key == _answered && d.State == Detour.Asked; })) _answered = null;       // refused: the host may ask him once more
            if (q != null && !q.Pick && _set.AutoCarry && installed)
            {
                _log.Write("links: yes by itself " + q.Key); Detour d = Detour.Read(_room.Via).Find(delegate(Detour x) { return x.Key == q.Key; });
                Tell("Máy bạn đang nối giúp " + LinkRules.NameOf(_room, d.A) + " và " + LinkRules.NameOf(_room, d.B) + ". Tắt được trong Cài đặt.", CheckLevel.Ok);
                _answered = q.Key; SendAnswer(q.Key, true); q = null;
            }
            string sig = q == null ? null : q.Key + q.Text + q.Stay + q.Choices.Count + (q.Choices.Count > 0 ? q.Choices[0].Id + q.Choices[0].Ms : "");
            if (sig != _askSig) { _askSig = sig; _ask = q; _dirty = true; if (q != null) _log.Write("links: question " + q.Key + " " + q.Title); }
            string warn = LinkRules.Warning(_room);
            if (warn != _linkSaid) { _linkSaid = warn; _dirty = true; _log.Write("links: " + (warn ?? "all pairs fine")); }
            if (_netLog.Step(_room, now)) _dirty = true;
        }

        /// <summary>Settings: others may go over this PC without a question. Needs the path service, so Windows is asked for it now; a No switches it off again.</summary>
        public void SetAutoCarry(bool on)
        {
            Post(delegate
            {
                if (_set.AutoCarry == on) return;
                _set.AutoCarry = on; SaveSettings(); _dirty = true; _linkAt = DateTime.MinValue; _log.Write("links: carries others without asking: " + on);
                if (on) { if (_path != null && !_path.Installed) InstallPath(null); return; }
                if (_room == null || _room.Phase != RoomPhase.Waiting) return;          // in a match everything stays as it is
                foreach (Detour d in Detour.Read(_room.Via)) if (d.State == Detour.Agreed && d.C == LinkRules.Short(_myId)) SendAnswer(d.Key, false);
            });
        }

        int[] _pings; string _pingRun;

        /// <summary>The list of F4 in the running game: how far every other player is from this PC, the same numbers as on the map of the network.</summary>
        void PingStep()
        {
            if (!InOwnMatch()) { _pings = null; return; }
            int[] ms = { -1, -1, -1, -1, -1, -1, -1, -1, -1 };
            foreach (Member m in _room.Members)
            {
                LinkReport.LinkLine l; string id = LinkRules.Short(m.Id);
                if (m.Id == _myId || id == null || !m.Online || m.Status == null || m.Status.WorldPlayer < 1 || m.Status.WorldPlayer > 8 || !_room.Plan.Order.Contains(m.Id)) continue;
                if (_linkReport.Lines.TryGetValue(id, out l)) ms[m.Status.WorldPlayer] = l.Ms;
            }
            if (_pings != null && _pingRun == _launchKey && string.Join(",", ms) == string.Join(",", _pings)) return;
            _pings = ms; _pingRun = _launchKey;
            _driver.SetPings(ms);                       // only put down for the driver: not worth a line in the log every time
        }

        public const int LagStandMs = 2500;            // the clock of the own game stands this long: it waits for somebody
        public const int JerkMs = 1500, JerkForMs = 10000;      // it stood so long (the clock is told once a game second, which is a whole second at normal speed): felt by everybody, and so long after that few lost packets are enough to name somebody
        public const int JerkLostMs = 15000;            // longer: somebody is gone, the room itself speaks of that
        public const int JerkNoteMs = 60000;            // the same line of the diary not more often than this
        DateTime _lagAt = DateTime.MinValue, _jerkAt = DateTime.MinValue, _jerkNoteAt = DateTime.MinValue; string _lagSeen, _lagSaid, _jerkWho; int _jerk;

        /// <summary>The match clock moves again after it stood: a jerk that everybody has felt is remembered for the line in the game and for the diary.</summary>
        void Jerked(DateTime now, int clock)
        {
            int ms = StandMs(now); if (ms < JerkMs || ms > JerkLostMs || clock <= 0 || !InOwnMatch() || _room.Phase != RoomPhase.Playing || Decided()) return;
            _jerkAt = now; _jerk = Math.Max(_jerk, ms); _log.Write("links: the match stood for " + ms + " ms at " + clock);
        }

        bool Decided() { return _stats != null && _stats.Final && _room != null && _room.Plan != null && _stats.MatchId == _room.Plan.MatchId && _stats.Attempt == _room.Plan.Attempt; }

        /// <summary>A few seconds after a jerk, when the measured loss has arrived: one line in the diary, whose connection it was as far as it can be seen.</summary>
        void JerkNote(DateTime now, List<Member> who)
        {
            if (_jerk == 0 || _netLog == null || _room == null || (who.Count == 0 && (now - _jerkAt).TotalMilliseconds < 3000)) return;
            int ms = _jerk; _jerk = 0; string key = string.Join(",", who.ConvertAll(delegate(Member m) { return m.Id; }).ToArray()); if (key == _jerkWho && (now - _jerkNoteAt).TotalMilliseconds < JerkNoteMs) return;
            _jerkNoteAt = now; _jerkWho = key; string sec = (ms / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
            if (who.Count == 0) { string none = "Trận bị khựng " + sec + " giây, chưa rõ do ai: các đường nối đều bình thường."; _netLog.Note(now, "Cả trận", none, 1); }
            else
            {
                List<string> names = new List<string>(); LinkPair worst = null;
                foreach (Member m in who) { names.Add(CoreUtil.Name(m)); LinkPair p = LinkRules.Worst(_room, m); if (p != null && (worst == null || p.Loss > worst.Loss)) worst = p; }
                string how = worst == null || worst.Ms < 0 ? "không trả lời" : worst.Loss >= LinkRules.WarnLoss ? "mất " + worst.Loss + "% gói tin, " + worst.Ms + " ms" : worst.Ms + " ms";
                string text = "Trận bị khựng " + sec + " giây do kết nối: " + how + "."; _netLog.Note(now, string.Join(", ", names.ToArray()), text, 2);
            }
            _dirty = true;
        }

        /// <summary>Inside the running game, on the own screen only: whose connection holds the match up ("name: connection problem..."). Looked at once a second; the line
        /// changes when two looks in a row agree, so a single late report of another PC names nobody wrongly. Nothing while the match is paused or decided.</summary>
        void LagStep(DateTime now)
        {
            if ((now - _lagAt).TotalMilliseconds < 1000) return;
            _lagAt = now; PingStep();
            string say = null;
            bool decided = Decided(); if (decided || _room == null || (now - _jerkAt).TotalMilliseconds > JerkForMs) _jerk = 0;
            if (_game.Phase == GamePhase.Playing && !_game.Hangs && !decided)
            {
                int stood = StandMs(now); bool stands = stood >= LagStandMs, jerks = stood >= JerkMs || (now - _jerkAt).TotalMilliseconds < JerkForMs;
                string me = CoreUtil.GameName(_set.Nickname) + " (you)";
                if (_room == null) say = _cutGame && stands ? me : null;
                else if (InOwnMatch() && (_room.Phase == RoomPhase.Playing || _room.Phase == RoomPhase.Interrupted))
                {
                    bool cut = _myIp != null && !_adapters.Exists(delegate(AdapterInfo a) { return a.Ip == _myIp; });      // the network of the room is gone on this PC
                    List<string> names = new List<string>();
                    List<Member> who = LinkRules.Trouble(_room, _myId, _links == null ? null : _linkReport, stands, cut, jerks); if (stood < JerkMs) JerkNote(now, who);
                    foreach (Member m in who) names.Add(m.Id == _myId ? me : CoreUtil.GameName(CoreUtil.Name(m)));
                    if (names.Count > 0) say = string.Join(", ", names.ToArray());
                }
            }
            if (say != _lagSeen) { _lagSeen = say; return; }
            if (say == _lagSaid) return;
            _lagSaid = say;
            _log.Write("links: trouble in the match: " + (say ?? "over"));
            Drv("SayLag " + (say ?? "(nobody)"), delegate { _driver.SayLag(say); });
        }

        /// <summary>The path service comes with the group network, one "Yes" for both. Who has the group network from an older client is asked by Windows once,
        /// when the new client is open; after a No there is only the button on the setup page.</summary>
        void PathStep()
        {
            bool old = _path != null && _path.Old, group = _path != null && _vlan != null && (_vlan.Phase == VlanPhase.NoGroup || _vlan.Phase == VlanPhase.Connecting || _vlan.Phase == VlanPhase.Ready), missing = group && (old || !_path.Installed);
            if (missing != _pathMissing || old != _pathOld) { _pathMissing = missing; _pathOld = old; _dirty = true; }
            if (!missing || (old ? _set.AddrAsked : _set.PathAsked) || _page != Page.Home || _room != null || _busy != null || _setupBusy || _pathBusy || GameBusy) return;
            _set.PathAsked = _set.AddrAsked = true; SaveSettings();
            Tell(old ? "Windows hỏi một lần để cập nhật phần mạng, từ sau vào nhóm nhanh hơn. Bấm Yes, sau này không hỏi lại." : "Windows hỏi một lần để cài phần nối vòng, dùng khi hai người nối với nhau bị yếu. Bấm Yes, sau này không hỏi lại.", CheckLevel.Ok);
            InstallPath(null);
        }

        void PutVia(string via)
        {
            if (via == (string.IsNullOrEmpty(_room.Via) ? null : _room.Via)) return;
            _log.Write("links: detours now " + (via ?? "none")); _rooms.HostUpdate(delegate(RoomState r) { r.Via = via; });
        }

        /// <summary>The one in the middle says yes or no.</summary>
        public void AnswerDetour(string key, bool yes)
        {
            Post(delegate
            {
                if (_room == null || key == null) return;
                _log.Write("links: own answer " + key + " " + yes); _answered = key; _ask = null; _askSig = null; _dirty = true;
                if (yes && _path != null && !_path.Installed) InstallPath(key); else SendAnswer(key, yes);
            });
        }

        void SendAnswer(string key, bool yes)
        {
            if (_room == null) return;
            if (_isHost) { _answered = null; OnDetour(_myId, key + (yes ? "|1" : "|0")); } else _rooms.Send(_room.HostId, "detour", key + (yes ? "|1" : "|0"));
        }

        void OnDetour(string from, string body)
        {
            if (!_isHost || _detours == null || body == null) return;
            string[] p = body.Split('|'); if (p.Length != 2) return;
            _log.Write("links: answer of " + CoreUtil.NameOf(_room, from) + ": " + body);
            PutVia(_detours.Answer(_room, from, p[0], p[1] == "1")); _linkAt = DateTime.MinValue;
        }

        /// <summary>The room host names the next one to ask (short id), or null = leave it to ZeroTier.</summary>
        public void PickDetour(string key, string member)
        {
            Post(delegate
            {
                if (_room == null || !_isHost || _detours == null) return;
                _log.Write("links: the host picks " + (member ?? "ZeroTier") + " for " + key); _ask = null; _askSig = null; _dirty = true;
                PutVia(_detours.Pick(_room, key, member)); _linkAt = DateTime.MinValue;
            });
        }

        public void SetDetour(string a, string b, string member)
        {
            Post(delegate
            {
                if (_room == null || !_isHost || _detours == null) return;
                _log.Write("links: the host sets " + (member ?? "ZeroTier") + " for " + a + " and " + b); _ask = null; _askSig = null; _dirty = true;
                string via = _detours.Set(_room, a, b, member); PutVia(via); _linkAt = DateTime.MinValue;
                Detour d = Detour.Read(via).Find(delegate(Detour x) { return (x.A == a && x.B == b) || (x.A == b && x.B == a); });       // _room still has the old one
                if (d != null && d.State == Detour.Agreed && d.C == LinkRules.Short(_myId) && _path != null && !_path.Installed) InstallPath(d.Key);      // a No to Windows takes it back
            });
        }

        /// <summary>How ZeroTier reaches that player.</summary>
        char Way(string ip)
        {
            if (_vlan == null || _vlan.Phase != VlanPhase.Ready || _vlan.Ip != _myIp || _vlan.Peers == null) return '?';
            foreach (VlanPeer p in _vlan.Peers) if (p.Ip == ip) return p.Direct ? 'd' : 'r';
            return '?';
        }

        public void InstallPath() { Post(delegate { InstallPath(null); }); }

        void InstallPath(string answer)
        {
            if (_path == null || _pathBusy) return;
            _pathBusy = true; string reason = null; bool old = _path.Old; _dirty = true;
            _log.Write("links: asking for admin rights to install the path service");
            Background("path install", delegate { reason = _path.InstallWithAdmin(); }, delegate
            {
                _pathBusy = false; _linkAt = DateTime.MinValue; if (!_path.Installed && _set.AutoCarry) { _set.AutoCarry = false; SaveSettings(); }
                _log.Write("links: path service " + (reason == null ? "installed" : "not installed: " + reason));
                Tell(reason ?? (old ? "Đã cập nhật phần mạng, từ lần sau vào nhóm nhanh hơn." : null) ?? "Đã cài phần nối vòng, Windows không hỏi lại nữa.", reason == null ? CheckLevel.Ok : CheckLevel.Warn);
                if (answer != null) SendAnswer(answer, reason == null);
            });
        }
    }
}
