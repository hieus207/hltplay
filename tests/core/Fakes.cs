// Fakes.cs : stand-ins for every service the core talks to. Used by the core tests (one simulated room in memory,
// time moved by hand) and, through tests\core\standin\, by build.cmd while a real part is still missing.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HLTPlay
{
    public sealed class TestClock : IAppClock
    {
        public DateTime Now = new DateTime(2026, 12, 25, 8, 0, 0, DateTimeKind.Utc);
        public DateTime UtcNow { get { return Now; } }
    }

    // ======================================================================== room
    /// <summary>One room in memory that several FakeRoomService share.</summary>
    public sealed class FakeHub
    {
        public static readonly FakeHub Shared = new FakeHub();
        public RoomState State;
        public readonly List<FakeRoomService> Clients = new List<FakeRoomService>(), Everybody = new List<FakeRoomService>();
        public readonly object Gate = new object();

        public FakeRoomService Client(string id)
        {
            for (int i = 0; i < Clients.Count; i++) if (Clients[i].MyId == id) return Clients[i];
            return null;
        }

        public void Broadcast()
        {
            if (State != null) State.Version++;
            foreach (FakeRoomService c in Clients.ToArray()) c.RaiseRoom();
        }

        /// <summary>The connection of this member is lost without a goodbye.</summary>
        public void Drop(string id)
        {
            FakeRoomService c = Client(id);
            if (c != null) { Clients.Remove(c); c.In = false; }
            if (State == null) return;
            Member m = CoreUtil.FindMember(State, id);
            if (m != null) m.Online = false;
            if (State.HostId == id) NewHost();
            Broadcast();
        }

        /// <summary>The connection of that member is there again: same seat, the status he had.</summary>
        public void Return(FakeRoomService c)
        {
            if (State == null || CoreUtil.FindMember(State, c.MyId) == null) return;
            if (!Clients.Contains(c)) Clients.Add(c);
            c.In = true; CoreUtil.FindMember(State, c.MyId).Online = true;
            Broadcast();
        }

        public void NewHost()
        {
            Member best = null;
            for (int i = 0; i < State.Members.Count; i++)
                if (State.Members[i].Online && (best == null || State.Members[i].Seat < best.Seat)) best = State.Members[i];
            if (best == null) { State = null; return; }
            State.HostId = best.Id;
        }
    }

    public class FakeRoomService : IRoomService, IPeopleNet, IRoomNets
    {
        public string Nets; public void SetNets(List<string> others, bool search) { Nets = string.Join(",", others.ToArray()) + (search ? "" : "!"); }
        // people: everybody of the hub sees everybody at once
        public Person MeNow; public bool Deaf; public readonly List<string> Asked = new List<string>();
        public event Action PeopleChanged; public event Action<RoomInvite> Invited; public event Action<string, string> InviteAnswered;
        static void Tell(Action a) { if (a != null) a(); }
        public void SetMe(Person me) { MeNow = me; if (!_hub.Everybody.Contains(this)) _hub.Everybody.Add(this); foreach (FakeRoomService f in _hub.Everybody) Tell(f.PeopleChanged); }
        public void SetHints(List<string> ips) { }
        public List<Person> People { get { List<Person> l = new List<Person>(); foreach (FakeRoomService f in _hub.Everybody) if (f != this) l.Add(CoreUtil.Copy(f.MeNow)); return l; } }
        public void Invite(string id, RoomInvite i)
        {
            foreach (FakeRoomService f in _hub.Everybody) if (f.MeNow.Id == id && !f.Deaf)
            { InviteAnswered(id, i.Key + "|got"); f.Invited(new RoomInvite { Key = i.Key, FromId = MeNow.Id, FromName = MeNow.Nickname, RoomName = i.RoomName, Address = i.Address, Players = i.Players }); }
        }
        public void AnswerInvite(string id, string key, string answer) { foreach (FakeRoomService f in _hub.Everybody) if (f.MeNow.Id == id) f.InviteAnswered(MeNow.Id, key + "|" + answer); }

        readonly FakeHub _hub;
        public string MyId, MyIp;
        public bool In;

        public FakeRoomService(FakeHub hub) { _hub = hub; }

        public event Action RoomsChanged;
        public event Action RoomChanged;
        public event Action<string> Closed;
        public event Action<RoomMessage> Message;
        public event Action<FileMessage> FileReceived;

        public void RaiseRoom() { Action h = RoomChanged; if (h != null) h(); }
        /// <summary>Tests: this PC is cut off from everybody and finds no room again: the others see it offline, the own client is told that the room is gone.</summary>
        public void LoseRoom(string why) { _hub.Drop(MyId); RaiseClosed(why); }
        void RaiseClosed(string why) { Action<string> h = Closed; if (h != null) h(why); }
        public void Deliver(RoomMessage m) { Action<RoomMessage> h = Message; if (h != null) h(m); }
        public void DeliverFile(FileMessage f) { Action<FileMessage> h = FileReceived; if (h != null) h(f); }

        public void Start(string memberId, string bindIp) { MyId = memberId; MyIp = bindIp; Action h = RoomsChanged; if (h != null) h(); }
        public void RefreshRooms() { Action h = RoomsChanged; if (h != null) h(); }

        public List<RoomInfo> Rooms
        {
            get
            {
                List<RoomInfo> l = new List<RoomInfo>();
                lock (_hub.Gate)
                {
                    RoomState s = _hub.State;
                    if (s == null) return l;
                    Member h = CoreUtil.FindMember(s, s.HostId);
                    RoomInfo r = new RoomInfo();
                    r.RoomId = s.RoomId; r.Name = s.RoomName; r.HostName = h == null ? "" : h.Nickname; r.HostIp = h == null ? "" : h.Ip; r.DataGroup = s.DataGroup;
                    r.Port = 47800; r.Players = s.Members.Count; r.MaxPlayers = 8; r.PingMs = 1; r.Phase = s.Phase; r.Mode = s.Mode;
                    r.HostKind = h == null ? GameKind.Unknown : h.Status.Kind;
                    l.Add(r);
                }
                return l;
            }
        }

        public void CreateRoom(string roomName, string dataGroup, Member me)
        {
            lock (_hub.Gate)
            {
                if (_hub.State != null) { RaiseClosed("Đã có một phòng khác đang mở ở địa chỉ này."); return; }
                MyId = me.Id;
                RoomState s = new RoomState();
                s.RoomId = CoreUtil.NewHex(8); s.RoomName = roomName; s.HostId = me.Id; s.DataGroup = dataGroup;
                Member m = CoreUtil.Copy(me);
                m.Seat = 1; m.Online = true;
                s.Members.Add(m);
                _hub.State = s;
                _hub.Clients.Add(this); In = true;
                _hub.Broadcast();
            }
        }

        public string JoinedAs;
        public void JoinRoom(string ip, int port, Member me)
        {
            JoinedAs = me.Ip + "|" + MyIp;
            lock (_hub.Gate)
            {
                RoomState s = _hub.State;
                if (s == null) { RaiseClosed("Chủ phòng đã đóng phòng."); return; }
                MyId = me.Id;
                Member old = CoreUtil.FindMember(s, me.Id);
                if (old != null) { old.Online = true; old.Nickname = me.Nickname; old.Ip = me.Ip; old.Status = CoreUtil.Copy(me.Status); old.Ready = false; }
                else
                {
                    if (s.Members.Count >= 8) { RaiseClosed("Phòng đã đủ 8 người."); return; }
                    Member m = CoreUtil.Copy(me);
                    m.Online = true; m.Seat = 1;
                    while (true)
                    {
                        bool taken = false;
                        for (int i = 0; i < s.Members.Count; i++) if (s.Members[i].Seat == m.Seat) taken = true;
                        if (!taken) break;
                        m.Seat++;
                    }
                    s.Members.Add(m);
                    s.Members.Sort(delegate(Member a, Member b) { return a.Seat.CompareTo(b.Seat); });
                }
                FakeRoomService before = _hub.Client(me.Id);
                if (before != null && before != this) { _hub.Clients.Remove(before); before.In = false; }
                if (!_hub.Clients.Contains(this)) _hub.Clients.Add(this);
                In = true;
                _hub.Broadcast();
            }
        }

        public void LeaveRoom()
        {
            lock (_hub.Gate)
            {
                if (!In) return;
                In = false;
                _hub.Clients.Remove(this);
                RoomState s = _hub.State;
                if (s != null)
                {
                    Member m = CoreUtil.FindMember(s, MyId);
                    if (m != null) s.Members.Remove(m);
                    if (s.HostId == MyId) _hub.NewHost();
                    if (_hub.State != null && _hub.State.Members.Count == 0) _hub.State = null;
                    _hub.Broadcast();
                }
            }
            RaiseClosed(null);
        }

        public RoomState Room { get { lock (_hub.Gate) return In && _hub.State != null ? CoreUtil.Copy(_hub.State) : null; } }
        public string RoomAddress { get { return In ? "10.0.0.1" : null; } }
        public bool IsHost { get { lock (_hub.Gate) return In && _hub.State != null && _hub.State.HostId == MyId; } }

        public void UpdateMe(Action<Member> edit)
        {
            lock (_hub.Gate)
            {
                if (!In || _hub.State == null) return;
                Member m = CoreUtil.FindMember(_hub.State, MyId);
                if (m == null) return;
                edit(m);
                m.Id = MyId;
                _hub.Broadcast();
            }
        }

        public void HostUpdate(Action<RoomState> edit)
        {
            lock (_hub.Gate)
            {
                if (!IsHost) return;
                edit(_hub.State);
                _hub.Broadcast();
            }
        }

        public void SendChat(string text)
        {
            lock (_hub.Gate)
            {
                if (!In || _hub.State == null) return;
                Member m = CoreUtil.FindMember(_hub.State, MyId);
                _hub.State.Chat.Add(new ChatLine { TimeUtc = DateTime.UtcNow, From = m == null ? "?" : m.Nickname, Text = text });
                _hub.Broadcast();
            }
        }

        public void GiveHost(string memberId)
        {
            lock (_hub.Gate)
            {
                Member m = CoreUtil.FindMember(_hub.State, memberId);
                if (!IsHost || m == null || !m.Online) return;
                _hub.State.HostId = memberId;
                _hub.Broadcast();
            }
        }

        public void Kick(string memberId)
        {
            FakeRoomService target;
            lock (_hub.Gate)
            {
                if (!IsHost) return;
                Member m = CoreUtil.FindMember(_hub.State, memberId);
                if (m != null) _hub.State.Members.Remove(m);
                target = _hub.Client(memberId);
                if (target != null) { _hub.Clients.Remove(target); target.In = false; }
                _hub.Broadcast();
            }
            if (target != null) target.RaiseClosed("Chủ phòng đã mời bạn ra khỏi phòng.");
        }

        public void Send(string toMemberId, string kind, string body)
        {
            if (!In) return;
            FakeRoomService[] all;
            lock (_hub.Gate) all = _hub.Clients.ToArray();
            foreach (FakeRoomService c in all)
                if (toMemberId == null || c.MyId == toMemberId) c.Deliver(new RoomMessage { FromId = MyId, Kind = kind, Body = body });
        }

        public void SendFile(string toMemberId, string fileId, byte[] data)
        {
            if (!In) return;
            FakeRoomService[] all;
            lock (_hub.Gate) all = _hub.Clients.ToArray();
            foreach (FakeRoomService c in all)
                if (toMemberId == null || c.MyId == toMemberId) c.DeliverFile(new FileMessage { FromId = MyId, FileId = fileId, Data = (byte[])data.Clone() });
        }

        public void Dispose() { if (In) LeaveRoom(); }
    }

    // ======================================================================== adapters, setup, settings
    public class FakeNetAdapters : INetAdapters
    {
        public List<AdapterInfo> Items = new List<AdapterInfo>();
        public event Action Changed;
        public FakeNetAdapters() : this("192.168.1.10") { }
        public FakeNetAdapters(string ip) { Items.Add(new AdapterInfo { Id = "lan", Name = "Ethernet", Kind = "LAN", Ip = ip, Mask = "255.255.255.0", Recommended = true }); }
        public List<AdapterInfo> List() { return CoreUtil.Copy(Items); }
        public void RaiseChanged() { Action h = Changed; if (h != null) h(); }
    }

    public class FakeSetupService : ISetupService
    {
        public GameKind Kind = GameKind.HD;
        public List<string> Groups = new List<string>(new string[] { "n" });
        public bool Bad;
        public GameInstall Inspect(string dir)
        {
            GameInstall g = new GameInstall { Dir = dir, Kind = Kind };
            for (int i = 0; i < Groups.Count; i++)
                g.Variants.Add(new GameVariant { ExePath = dir + "\\EMPIRESX.EXE", Kind = Kind, DataFile = "data\\empires.dat", DataGroup = Groups[i], HasCncDdraw = XArena != null && dir == XArena, Widths = new int[] { 1024, 1280 } });
            return g;
        }
        public static string NextXArena; public string XArena = NextXArena;                           // a folder of XArena, which has cnc-ddraw
        public List<string> FindGameFolders() { return new List<string>(XArena == null ? new string[] { "X:\\Fake\\AoE" } : new string[] { "X:\\Fake\\AoE", XArena }); }
        public SetupReport Check(string gameDir, string saveDir)
        {
            SetupReport r = new SetupReport { Game = Inspect(gameDir) };
            r.Items.Add(new CheckItem { Key = "game", Level = CheckLevel.Ok, Title = "Game", Detail = gameDir });
            r.Items.Add(new CheckItem { Key = "directplay", Level = Bad ? CheckLevel.Bad : CheckLevel.Ok, Title = "DirectPlay", Detail = Bad ? "Windows chưa bật DirectPlay. Bấm Sửa để bật." : "Đã bật.", Fixable = Bad });
            r.CanPlay = !Bad;
            return r;
        }
        public string FixWithAdmin(string gameDir) { Bad = false; return null; }
        public string AllowFirewall(string gameDir) { return null; }
        public string TurnOnFirewall(string gameDir) { return null; }
        public int RunElevatedSetup(string gameDir, bool firewall) { return 0; }
    }

    public class FakeSettingsStore : ISettingsStore
    {
        public Settings Value = new Settings();
        public string _dir;
        public FakeSettingsStore() : this(null) { }
        public FakeSettingsStore(string profileDir) { _dir = profileDir ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HLTPlay-standin"); }
        public string ProfileDir { get { return _dir; } }
        public Settings Load() { return CoreUtil.Copy(Value); }
        public void Save(Settings settings) { Value = CoreUtil.Copy(settings); }
    }

    public class FakeVirtualLan : IVirtualLan
    {
        public VlanState Now = new VlanState { Phase = VlanPhase.NotInstalled };
        public List<string> Calls = new List<string>();
        public event Action Changed;
        public VlanState State { get { return Now; } }
        public void Set(VlanPhase phase, string ip) { Now = new VlanState { Phase = phase, Ip = ip, GroupCode = Now.GroupCode }; Action h = Changed; if (h != null) h(); }
        public void Put(VlanState s) { Now = s; Action h = Changed; if (h != null) h(); }
        public void Refresh() { }
        public void Connect(string groupCode) { Calls.Add("connect " + groupCode); }
        public void Disconnect() { Calls.Add("disconnect"); }
        public void Tidy() { Calls.Add("tidy"); }
        public string NewGroupCode() { return "ABCD2345"; }
        public string NormalizeCode(string text)
        {
            if (text == null) return null;
            string t = text.Replace("-", "").Replace(" ", "").ToUpperInvariant();
            return t.Length == 8 ? t : null;
        }
        public string InstallWithAdmin() { Calls.Add("install"); return null; }
        public string RemoveWithAdmin() { Calls.Add("remove"); return null; }
        public int RunElevatedInstall() { return 0; }
        public int RunElevatedRemove() { return 0; }
        public void Dispose() { }
    }

    // ======================================================================== saves
    public class FakeSaveStore : ISaveStore
    {
        public sealed class Entry { public string Name; public byte[] Data; public bool Broken; public DateTime Written; }
        public readonly List<Entry> Files = new List<Entry>();
        public readonly Dictionary<string, MatchRecord> Records = new Dictionary<string, MatchRecord>();
        public string Tag = "";
        public GameKind Kind = GameKind.HD;
        string _dir = "X:\\Fake\\AoE";
        static int _nonce;
        public static FakeSaveStore Current;            // stand-in exe: the store the fake game writes to

        public FakeSaveStore() { }
        public FakeSaveStore(string profileDir, string saveTag) { Tag = saveTag ?? ""; }

        public static byte[] MakeData(string matchId, int attempt, int timeMs, string pc)
        {
            return Encoding.UTF8.GetBytes("FAKESAVE|" + matchId + "|" + attempt + "|" + timeMs + "|" + pc + "|" + (++_nonce));
        }

        /// <summary>What the game does when it saves.</summary>
        public void GameWrote(string name, int timeMs, string pc)
        {
            string id; int attempt; char slot;
            if (!ParseName(name, out id, out attempt, out slot)) return;
            Entry e = null;
            for (int i = 0; i < Files.Count; i++) if (Files[i].Name == name) e = Files[i];
            if (e == null) { e = new Entry { Name = name }; Files.Add(e); }
            e.Data = MakeData(id, attempt, timeMs, pc); e.Broken = false; e.Written = DateTime.UtcNow;
        }

        static bool ParseName(string name, out string id, out int attempt, out char slot)
        {
            id = null; attempt = 0; slot = '?';
            string[] p = name.Split('_');                // lan_<id>_<attempt><tag>_<slot>.gmx
            if (p.Length != 4 || p[0] != "lan" || p[3].Length < 1) return false;
            id = p[1]; slot = p[3][0];
            return p[2].Length >= 2 && int.TryParse(p[2].Substring(0, 2), out attempt);
        }

        public void SetGameDir(string dir) { _dir = dir; }
        public string SaveDir;
        public void SetSaveDir(string dir) { SaveDir = dir; }

        public SaveInfo Inspect(string file) { return InfoOf(Find(System.IO.Path.GetFileName(file))); }

        Entry Find(string name)
        {
            for (int i = 0; i < Files.Count; i++) if (Files[i].Name == name) return Files[i];
            return null;
        }

        SaveInfo InfoOf(Entry e)
        {
            if (e == null || e.Broken) return null;
            string[] d = Encoding.UTF8.GetString(e.Data).Split('|');
            string id; int attempt; char slot;
            if (d.Length < 5 || d[0] != "FAKESAVE" || !ParseName(e.Name, out id, out attempt, out slot)) return null;
            SaveInfo s = new SaveInfo();
            s.Hash = CoreUtil.Sha1Hex(e.Data); s.MatchId = id; s.Attempt = attempt; s.File = _dir + "\\savegame\\" + e.Name;
            s.Kind = Kind; s.WorldTimeMs = int.Parse(d[3], CultureInfo.InvariantCulture); s.WrittenUtc = e.Written; s.Size = e.Data.Length;
            s.AtDrop = slot == 'x';
            MatchRecord r;
            if (Records.TryGetValue(id, out r)) s.Match = CoreUtil.Copy(r);
            return s;
        }

        public List<SaveInfo> List()
        {
            List<SaveInfo> l = new List<SaveInfo>();
            for (int i = 0; i < Files.Count; i++)
            {
                SaveInfo s = InfoOf(Files[i]);
                if (s == null) continue;
                if (!MatchRecord.Allows(s.Match, s)) continue;
                l.Add(s);
            }
            l.Sort(delegate(SaveInfo a, SaveInfo b)
            {
                if (a.MatchId != b.MatchId)
                {
                    DateTime ta = a.Match == null ? DateTime.MinValue : a.Match.StartedUtc, tb = b.Match == null ? DateTime.MinValue : b.Match.StartedUtc;
                    int c = tb.CompareTo(ta);
                    return c != 0 ? c : string.CompareOrdinal(a.MatchId, b.MatchId);
                }
                return MatchRules.CompareNewest(b, a);
            });
            return l;
        }

        public byte[] ReadBytes(SaveInfo save)
        {
            Entry e = save == null || save.File == null ? null : Find(System.IO.Path.GetFileName(save.File));
            return e == null ? null : (byte[])e.Data.Clone();
        }

        public SaveInfo Import(byte[] data, MatchRecord match, int attempt)
        {
            if (data == null || match == null) return null;
            string[] d = Encoding.UTF8.GetString(data).Split('|');
            if (d.Length < 5 || d[0] != "FAKESAVE") return null;
            string name = "lan_" + match.MatchId + "_" + attempt.ToString("00") + Tag + "_i.gmx";
            Entry e = Find(name);
            if (e == null) { e = new Entry { Name = name }; Files.Add(e); }
            e.Data = (byte[])data.Clone(); e.Broken = false; e.Written = DateTime.UtcNow;
            if (!Records.ContainsKey(match.MatchId)) Records[match.MatchId] = CoreUtil.Copy(match);
            return InfoOf(e);
        }

        public SaveInfo Protect(SaveInfo save)
        {
            Entry src = save == null || save.File == null ? null : Find(System.IO.Path.GetFileName(save.File));
            if (src == null) return null;
            string name = src.Name.Substring(0, src.Name.LastIndexOf('_')) + "_k.gmx";
            Entry e = Find(name);
            if (e == null) { e = new Entry { Name = name }; Files.Add(e); }
            e.Data = (byte[])src.Data.Clone(); e.Broken = false; e.Written = DateTime.UtcNow;
            return InfoOf(e);
        }

        public void WriteMatch(MatchRecord match) { Records[match.MatchId] = CoreUtil.Copy(match); }
        public MatchRecord ReadMatch(string matchId) { MatchRecord r; return matchId != null && Records.TryGetValue(matchId, out r) ? CoreUtil.Copy(r) : null; }
        public void Prune() { }
    }

    // ======================================================================== game
    /// <summary>All fake games of one test: sessions by name, one shared match clock per session.</summary>
    public sealed class FakeGames
    {
        public static readonly FakeGames Shared = new FakeGames();
        public sealed class Session
        {
            public string Name; public List<FakeGameDriver> In = new List<FakeGameDriver>(); public Dictionary<FakeGameDriver, int> Rows = new Dictionary<FakeGameDriver, int>();
            public bool Started, Paused; public int ClockMs, StallMs, DropAtMs; public bool DropPending, Hold;
        }
        public readonly Dictionary<string, Session> Sessions = new Dictionary<string, Session>();
        public readonly List<FakeGameDriver> Drivers = new List<FakeGameDriver>();
        public int StallAfterLossMs = 12000;             // how long the world stands still before the game removes a lost player
        System.Threading.Timer _timer;

        /// <summary>Stand-in exe: time runs by itself.</summary>
        public void AutoRun() { if (_timer == null) _timer = new System.Threading.Timer(delegate { lock (this) Advance(250); }, null, 250, 250); }

        public void Advance(int ms)
        {
            foreach (Session s in new List<Session>(Sessions.Values))
            {
                if (!s.Started || s.Paused) continue;
                if (s.StallMs > 0)
                {
                    s.StallMs -= ms;
                    if (s.StallMs <= 0 && s.DropPending) { s.DropPending = false; s.DropAtMs = s.ClockMs; if (s.Hold) { s.Hold = false; s.Paused = true; } }
                    continue;
                }
                int before = s.ClockMs;
                s.ClockMs += ms;
                foreach (FakeGameDriver d in s.In.ToArray()) d.ClockMoved(before, s.ClockMs);
            }
            foreach (FakeGameDriver d in Drivers.ToArray()) d.Advance(ms);
        }

        /// <summary>New match: the players press start in the game's lobby.</summary>
        public void StartInGame(string session)
        {
            Session s;
            if (Sessions.TryGetValue(session, out s)) foreach (FakeGameDriver d in s.In.ToArray()) d.BeginLoading();
        }
    }

    public sealed class FakeDdraw : IDdrawFile
    {
        public bool There; public string Fails; public int Installs;
        public string Problem() { return There ? null : "no file"; }
        public string Install(Action<int> percent) { Installs++; if (Fails != null) return Fails; There = true; return null; }
        public void Remove() { There = false; }
    }

    public class FakeGameDriver : IGameDriver, IGameStats
    {
        public void Slow() { lock (_games) { _st.SlowUps++; Raise(); } }
        public void FailNow(string text) { lock (_games) { _st.Error = text; Set(GamePhase.Failed, "x"); } }
        MatchStats _stats;
        /// <summary>What the driver hands out. An end (Final) is in the world of every game of the match: the numbers of the others show from then on who is out,
        /// as the result of every player is read from the own game.</summary>
        public MatchStats Stats
        {
            get { return _stats; }
            set
            {
                _stats = value;
                if (value == null || !value.Final) return;
                lock (_games)
                    if (_session != null)
                        foreach (FakeGameDriver d in _session.In)
                            if (d != this && CoreUtil.IsInMatch(d._st.Phase) && (d._stats == null || !d._stats.Final)) { d._stats = Running(value); d.Raise(); }
            }
        }

        static MatchStats Running(MatchStats end)
        {
            MatchStats m = new MatchStats { MatchId = end.MatchId, Attempt = end.Attempt, TimeMs = end.TimeMs, TakenUtc = end.TakenUtc };
            foreach (PlayerStats p in end.Players) m.Players.Add(p.Copy());
            return m;
        }

        /// <summary>Tests: the driver of a client up to 0.3.12 calls the match over although no game shows a loser (its player looked at the score screen).</summary>
        public void Claim(MatchStats end) { _stats = end; Raise(); }

        /// <summary>Tests: the game of this PC takes no step, or does again.</summary>
        public void Hang(bool on) { lock (_games) { _st.Hangs = on; Raise(); } }

        /// <summary>Tests: the network of this PC is gone. Its game stays in the match with a clock that stands, the games of the others wait for it.</summary>
        public void CutOff() { lock (_games) Leave(); }

        public string Lag;                              // the line "...: connection problem..." that is shown now; null = none
        public int[] Pings;
        public void SetPings(int[] ms) { lock (_games) Pings = ms; }
        public void SayLag(string names) { lock (_games) { Lag = names; Calls.Add("lag " + (names ?? "-")); } }
        readonly FakeGames _games;
        public FakeSaveStore Store;                     // where "the game" writes its saves
        public string Pc = "pc";
        public int SlowMenuMs;                          // so much longer from the start of the game to "waiting for the turn"
        public int FailStarts;                          // the next n starts: the game ends at once
        public int WalkJoins;                           // the next n joins fall back to the menus of the game, 20 s
        public int HangJoins;                           // the next n joins never get into the lobby
        public string SyncSalt = "";                    // tests: make this PC differ
        public int NewMatchNumber;                      // tests: player number in a new match, 0 = join order
        public GameLaunch Options;
        public List<string> Calls = new List<string>();
        GameStatus _st = new GameStatus();
        FakeGames.Session _session;
        int _inPhase, _slot;
        bool _hung, _ready;

        public FakeGameDriver(FakeGames games) { _games = games; lock (games) games.Drivers.Add(this); }

        public event Action Changed;
        public GameStatus Status { get { lock (_games) return CoreUtil.Copy(_st); } }

        void Set(GamePhase p, string step)
        {
            _st.Phase = p; _st.Step = step; _inPhase = 0;
            Raise();
        }
        void Raise() { Action h = Changed; if (h != null) h(); }

        public void Launch(GameLaunch options)
        {
            lock (_games)
            {
                Calls.Add("launch");
                Leave();
                Options = options; _hung = false; _ready = false; _slot = options.FirstSlot;
                _st = new GameStatus();
                Set(GamePhase.Starting, "Đang mở game…");
            }
        }

        void Leave()
        {
            if (_session == null) return;
            FakeGames.Session s = _session;
            _session = null;
            s.In.Remove(this); s.Rows.Remove(this);
            if (s.Started && s.In.Count > 0 && s.DropAtMs == 0) { s.StallMs = _games.StallAfterLossMs; s.DropPending = true; }
            if (s.In.Count == 0) _games.Sessions.Remove(s.Name);
        }

        public void Advance(int ms)
        {
            _inPhase += ms;
            switch (_st.Phase)
            {
                case GamePhase.Starting:
                    if (_inPhase >= 500 && FailStarts > 0) { FailStarts--; _st.Error = "Game vừa mở đã tự tắt, nó báo: \"Could not initialize graphics system.\" (mã 0, file X.EXE). Hãy thử mở game bằng tay trên máy này xem có lên không."; Set(GamePhase.Failed, "Không thành công"); break; }
                    if (_inPhase >= 500) Set(GamePhase.Menu, "Đang vào mục chơi mạng…"); break;
                case GamePhase.Menu:
                    if (_inPhase < 500 + SlowMenuMs) break;
                    if (Options.CreatesSession)
                    {
                        _session = new FakeGames.Session { Name = Options.SessionName };
                        _games.Sessions[Options.SessionName] = _session;
                        _session.In.Add(this); _session.Rows[this] = 1;
                        _st.LobbyPlayers = 1;
                        Set(GamePhase.InLobby, "Đã mở phòng trong game.");
                    }
                    else Set(GamePhase.WaitingTurn, "Chờ tới lượt vào phòng trong game.");
                    break;
                case GamePhase.Joining:
                    if (_hung || _inPhase < 1000) break;
                    if (WalkJoins > 0) { WalkJoins--; SlowMenuMs = 20000; Set(GamePhase.Menu, "Đang vào mục chơi mạng…"); break; }
                    FakeGames.Session s;
                    if (!_games.Sessions.TryGetValue(Options.SessionName, out s) || s.Started)
                    { _st.Error = "Không thấy phòng trong game ở " + Options.HostIp + "."; Set(GamePhase.Failed, "Không vào được."); break; }
                    int row = s.In.Count == 0 ? 0 : s.In[0].Options.Rows.Find(delegate(KeyValuePair<int, string> r) { return r.Value == Options.PlayerName && !s.Rows.ContainsValue(r.Key); }).Key;
                    if (row == 0) { row = 1; while (s.Rows.ContainsValue(row)) row++; }        // the first free one, like the game
                    s.Rows[this] = row; _session = s; s.In.Add(this);
                    foreach (FakeGameDriver d in s.In) d._st.LobbyPlayers = s.In.Count;
                    Set(GamePhase.InLobby, "Đã vào phòng trong game.");
                    break;
                case GamePhase.Loading:
                    if (_session == null) break;           // on his way out of the lobby
                    if (_inPhase < 1000) break;
                    if (Options.LoadFile != null)
                    {
                        _st.WorldPlayer = Options.LoadWorldPlayer; _session.ClockMs = Options.LoadWorldTimeMs; _session.Started = true; _session.Paused = true;
                        _st.WorldTimeMs = _session.ClockMs;
                        Set(GamePhase.Paused, "Đã nạp bản lưu, đang tạm dừng.");
                    }
                    else
                    {
                        _st.WorldPlayer = NewMatchNumber != 0 ? NewMatchNumber : Options.ExpectedNumber; _session.Started = true;
                        Set(GamePhase.Playing, "Đang chơi.");
                    }
                    break;
                case GamePhase.Playing:
                case GamePhase.Paused:
                    if (_session == null) break;
                    GamePhase want = _session.Paused ? GamePhase.Paused : GamePhase.Playing;
                    bool tell = _st.WorldTimeMs != _session.ClockMs || _st.DropAtMs != _session.DropAtMs;
                    _st.WorldTimeMs = _session.ClockMs; _st.DropAtMs = _session.DropAtMs;
                    if (want != _st.Phase) Set(want, want == GamePhase.Paused ? "Đang tạm dừng." : "Đang chơi.");
                    else if (tell) Raise();
                    break;
            }
        }

        public void BeginLoading() { if (_st.Phase == GamePhase.InLobby) Set(GamePhase.Loading, "Đang vào trận…"); }

        public void ClockMoved(int before, int after)
        {
            if (!CoreUtil.IsInMatch(_st.Phase) || Options == null || Options.SaveIntervalMs <= 0) return;
            int t = (after / Options.SaveIntervalMs) * Options.SaveIntervalMs;
            if (t <= before || t == 0) return;
            Write(Options.SavePrefix + _slot + ".gmx", t, false);
            _slot = (_slot + 1) % Math.Max(1, Options.SaveSlots);
        }

        void Write(string name, int t, bool atDrop)
        {
            FakeSaveStore st = Store ?? FakeSaveStore.Current;
            if (st != null) st.GameWrote(name, t, Pc);
            _st.Saves.Add(new SaveStamp { File = name, WorldTimeMs = t, Sync = "S" + t + SyncSalt, AtDrop = atDrop });
            Raise();
        }

        public void JoinNow(bool straight)
        {
            lock (_games)
            {
                Calls.Add("join");
                if (_st.Phase != GamePhase.WaitingTurn) return;
                if (HangJoins > 0) { HangJoins--; _hung = true; }
                Set(GamePhase.Joining, "Đang vào phòng trong game…");
            }
        }

        public void ReadyUp() { lock (_games) { Calls.Add("ready"); _ready = true; } }

        public void PressStart()
        {
            lock (_games)
            {
                Calls.Add("start");
                if (_session == null || _st.Phase != GamePhase.InLobby) return;
                foreach (FakeGameDriver d in _session.In) if (!d._ready) return;      // the game answers with its OK dialog
                foreach (FakeGameDriver d in _session.In.ToArray()) d.BeginLoading();
            }
        }

        public void SaveNow()
        {
            lock (_games)
            {
                Calls.Add("savenow");
                if (CoreUtil.IsInMatch(_st.Phase)) Write(Options.SavePrefix + "x.gmx", _session != null ? _session.ClockMs : _st.WorldTimeMs, true);
            }
        }

        public void SetPaused(bool paused) { lock (_games) { Calls.Add("pause " + paused); if (_session != null && _session.Started) _session.Paused = paused; } }

        public int Row { get { lock (_games) return _session == null ? 0 : _session.Rows[this]; } }
        public void PrepareJoin(bool straight) { lock (_games) Calls.Add("list"); }
        public void HoldAfterDrop(bool pause, bool alone, string who) { lock (_games) Calls.Add("hold " + pause + " " + alone + " " + who); if (alone) Close(); else if (pause && _session != null) { if (_session.StallMs > 0) _session.Hold = true; else SetPaused(true); } }
        public void ForgetDrop() { lock (_games) if (_session != null) _session.DropAtMs = 0; }
        public void PlayOnAfterDrop() { lock (_games) { Calls.Add("playon"); if (_session != null) { _session.DropAtMs = 0; _session.Hold = false; } } SetPaused(false); }

        public void Close()
        {
            lock (_games)
            {
                Calls.Add("close");
                if (_st.Phase == GamePhase.None || _st.Phase == GamePhase.Closed || _st.Phase == GamePhase.Crashed) return;
                Leave();
                Set(GamePhase.Closed, "Đã đóng game.");
            }
        }

        /// <summary>Tests: the player leaves the match through the menu of the game.</summary>
        public void LeaveByMenu()
        {
            lock (_games)
            {
                FakeGames.Session s = _session;
                Leave();
                if (s != null && s.DropPending) { s.DropPending = false; s.StallMs = 0; s.DropAtMs = s.ClockMs; }       // measured: the others see him go at once, their clocks run on
                Set(GamePhase.Closed, "Bạn đã thoát game");
            }
        }

        /// <summary>Tests: Cancel in the lobby of the game, measured: he is "loading" for 5 s, the R2R of another one crashes at once.</summary>
        public void CancelLobby(FakeGameDriver r2r) { lock (_games) { r2r.Crash(); Leave(); Set(GamePhase.Loading, "Đang tạo trận mới…"); } }

        /// <summary>Tests: any phase, as the real driver may report it; the own number in the lobby that is not the wished one.</summary>
        public void Report(GamePhase p) { lock (_games) Set(p, "thử"); }
        public void Number(int n) { lock (_games) { _st.Number = n; Set(_st.Phase, "số " + n); } }

        /// <summary>Tests: this PC is at the scores.</summary>
        public void Finish() { lock (_games) Set(GamePhase.Finished, "Trận đã kết thúc"); }

        /// <summary>Tests: the game process dies.</summary>
        public void Crash()
        {
            lock (_games)
            {
                Leave();
                _st.Error = "Game bị tắt đột ngột.";
                Set(GamePhase.Crashed, "Game đã tắt.");
            }
        }

        /// <summary>Tests: the PC is gone; nobody hears of this game again.</summary>
        public void Vanish() { lock (_games) { Leave(); _games.Drivers.Remove(this); } }

        public void BringToFront() { Calls.Add("front"); }
        public void Dispose() { lock (_games) { Leave(); _games.Drivers.Remove(this); } }
    }
}
