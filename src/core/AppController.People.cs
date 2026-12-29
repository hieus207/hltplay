// AppController.People.cs : who else is there with the client open (NetPeople.cs), and invitations into the room.
using System;
using System.Collections.Generic;

namespace DeCheLan
{
    public sealed partial class AppController : IAppPeople
    {
        const int InviteOpenMs = 60000, InviteLostMs = 6000, InviteNoMs = 20000;
        sealed class Sent { public string Key, State; public DateTime At; }        // State: sent, got, no, busy, lost
        IPeopleNet _pplNet; List<Person> _people = new List<Person>(); readonly Dictionary<string, Sent> _sent = new Dictionary<string, Sent>();
        PeerNames _peerNames; List<string> _quiet = new List<string>();
        string _meSig, _pplSig, _sentRoom, _hintSig; RoomInvite _inviteAsk; DateTime _inviteAt, _pplAt = DateTime.MinValue;

        void UsePeople()
        {
            _pplNet = _rooms as IPeopleNet; if (_pplNet == null) return;
            _peerNames = new PeerNames(System.IO.Path.Combine(_settingsStore.ProfileDir, "names.txt"), delegate(string t) { _log.Write(t); });
            _pplNet.PeopleChanged += delegate { Post(delegate { _pplAt = DateTime.MinValue; PeopleStep(_clock.UtcNow); }); };
            _pplNet.Invited += delegate(RoomInvite i) { Post(delegate { OnInvited(i); }); };
            _pplNet.InviteAnswered += delegate(string id, string a) { Post(delegate { OnInviteAnswer(id, a); }); };
        }

        PersonState OwnState()
        {
            if (GameBusy) return PersonState.Playing;
            if (_room != null) return _room.Phase == RoomPhase.Playing || _room.Phase == RoomPhase.Preparing ? PersonState.Playing : PersonState.InRoom;
            return _page == Page.Home && _busy == null && GameUsable ? PersonState.Free : PersonState.Busy;
        }

        void PeopleStep(DateTime now)
        {
            if (_pplNet == null || (now - _pplAt).TotalMilliseconds < 1000) return;
            _pplAt = now;
            Person me = new Person { Id = _myId, Nickname = _set.Nickname, State = OwnState(), RoomName = _room == null ? null : _room.RoomName, RoomId = _room == null ? null : _room.RoomId };
            string sig = me.Nickname + "|" + me.State + "|" + me.RoomId + "|" + me.RoomName;
            if (sig != _meSig) { _meSig = sig; _pplNet.SetMe(me); }
            List<string> ips = new List<string>(); if (_vlan != null && _vlan.Phase == VlanPhase.Ready && _vlan.Peers != null) foreach (VlanPeer p in _vlan.Peers) if (p.Ip != null) ips.Add(p.Ip);
            sig = string.Join(",", ips.ToArray()); if (sig != _hintSig) { _hintSig = sig; _pplNet.SetHints(ips); }

            string room = _room == null ? null : _room.RoomId; if (room != _sentRoom) { _sentRoom = room; _sent.Clear(); }
            foreach (string id in new List<string>(_sent.Keys))
            {
                Sent x = _sent[id]; double age = (now - x.At).TotalMilliseconds;
                if (x.State == "sent" && age > InviteLostMs) { x.State = "lost"; _log.Write("people: the invitation to " + id.Substring(0, 8) + " did not arrive"); }
                else if ((x.State == "got" && age > InviteOpenMs) || ((x.State == "no" || x.State == "busy") && age > InviteNoMs)) _sent.Remove(id);        // may be asked again
            }
            if (_inviteAsk != null && ((now - _inviteAt).TotalMilliseconds > InviteOpenMs || OwnState() != PersonState.Free)) { _inviteAsk = null; _dirty = true; }

            List<Person> l = _pplNet.People; sig = "";
            foreach (Person p in l) { Sent x; if (_sent.TryGetValue(p.Id, out x)) p.Invite = x.State; sig += p.Id + p.Nickname + "|" + p.State + p.RoomId + p.RoomName + p.Invite + ";"; }
            if (sig != _pplSig) { _pplSig = sig; _people = l; _dirty = true; }
            List<string> quiet = _peerNames.Quiet(_vlan != null && _vlan.Phase == VlanPhase.Ready ? _vlan.Peers : null, l, now); _peerNames.Save(now, false);
            if (string.Join("\t", quiet.ToArray()) != string.Join("\t", _quiet.ToArray()) || quiet.Count != _quiet.Count) { _quiet = quiet; _dirty = true; }
        }

        public void Invite(string id)
        {
            Post(delegate
            {
                if (_pplNet == null || _room == null || id == null || (_room.Phase != RoomPhase.Waiting && _room.Phase != RoomPhase.Interrupted)) return;
                string addr = _rooms.RoomAddress; Person p = _people.Find(delegate(Person x) { return x.Id == id; }); if (p == null || addr == null) return;
                if (_room.Members.Count >= 8) { Tell("Phòng đã đủ 8 người.", CheckLevel.Warn); return; }
                string key = CoreUtil.NewHex(16); _sent[id] = new Sent { Key = key, State = "sent", At = _clock.UtcNow };
                _log.Write("people: invites " + p.Nickname + " to " + addr);
                _pplNet.Invite(id, new RoomInvite { Key = key, RoomName = _room.RoomName, Address = addr, Players = _room.Members.Count });
                _pplAt = DateTime.MinValue; PeopleStep(_clock.UtcNow);
            });
        }

        void OnInviteAnswer(string id, string answer)
        {
            string[] a = answer.Split('|'); Sent x; if (a.Length != 2 || !_sent.TryGetValue(id, out x) || x.Key != a[0] || x.State == "no") return;
            _log.Write("people: answer " + a[1] + " of " + id.Substring(0, 8));
            x.State = a[1] == "yes" ? "got" : a[1]; if (a[1] != "got") x.At = _clock.UtcNow;
            _pplAt = DateTime.MinValue; PeopleStep(_clock.UtcNow);
        }

        void OnInvited(RoomInvite i)
        {
            bool free = OwnState() == PersonState.Free && _inviteAsk == null; _log.Write("people: " + i.FromName + " invites to " + i.Address + (free ? "" : ", but busy"));
            if (!free) { _pplNet.AnswerInvite(i.FromId, i.Key, "busy"); return; }
            _inviteAsk = i; _inviteAt = _clock.UtcNow; _dirty = true;
        }

        public void AnswerInvite(string key, bool yes)
        {
            Post(delegate
            {
                RoomInvite i = _inviteAsk; if (i == null || i.Key != key) return;
                _inviteAsk = null; _dirty = true; _pplNet.AnswerInvite(i.FromId, i.Key, yes ? "yes" : "no");
                if (yes) JoinByIp(i.Address);
            });
        }
    }
}
