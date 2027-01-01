// FakeApp.cs : an app without network and game, with made-up data for every scene of the interface.
// Used for the pictures (UiHost.RenderScenes) and for trying the window by hand (UiHost.Run(FakeApp.Scene("home-rooms"))).
#if !RELEASE
using System;
using System.Collections.Generic;
using System.Threading;

namespace HLTPlay
{
    internal sealed class FakeApp : IApp, IAppVlan, IAppUpdate, IAppHistory, IAppLinks, IAppPeople, IAppTray, IAppLanguage, IAppLook, IAppHelp
    {
        public string PlayerId { get { return "7c1f0a94be2d4d0b9f3e65a1c8d27e40"; } }
        public void ConnectSite(string link) { bool on = link != null; Set(delegate(AppState s) { s.Site = new SiteState { On = on, Linked = on, Host = "c.example.com", Text = on ? "Đã nối c.example.com. Trận 4v4 tự gửi khi kết thúc." : null }; }); }
        List<MatchStats> _history = new List<MatchStats>();
        public List<MatchStats> History() { return _history; }

        public static readonly DateTime Now = new DateTime(2026, 12, 25, 22, 50, 0, DateTimeKind.Local);

        public static readonly string[] SceneNames =
        {
            "setup-first", "setup-problems", "setup-ok",
            "home-rooms", "home-resume", "home-empty", "home-busy", "home-notices",
            "nhom-not-installed", "nhom-installing", "nhom-service-down", "nhom-no-group", "nhom-enter-code", "nhom-connecting", "nhom-moving", "nhom-ready", "nhom-failed",
            "home-no-vlan",
            "room-new-host", "room-new-guest", "room-load-host", "room-load-guest", "room-problems",
            "room-preparing", "room-lobby", "room-playing", "room-paused-load",
            "room-interrupted-host", "room-interrupted-guest", "room-leave-question",
            "help-cnc", "help-xarena", "help-slow", "setup-ddraw", "setup-low", "setup-ip6", "ip6-ask", "link-ask", "link-pick", "link-warn", "invite-ask", "room-invite", "net-map-8", "net-map-one", "net-map-pick", "net-map-via", "net-map-why", "net-map-log", "net-map-4", "net-map-2", "net-map-1",
            "stats-8", "stats-hover", "stats-2", "history", "history-empty",
            "noel-home-rooms", "noel-home-empty", "noel-invite-ask", "noel-room-new-host", "noel-room-invite", "noel-room-playing", "noel-room-load-host", "noel-room-interrupted-host", "noel-room-new-guest", "noel-room-preparing", "noel-room-paused-load", "noel-room-problems", "noel-room-leave-question", "noel-history-empty", "noel-setup-low", "noel-history"
        };

        AppState _s = new AppState();
        public bool Crowded, Scaled;
        public string ClickText;                        // a button that is pressed before the picture is taken
        public readonly List<KeyValuePair<string, CheckLevel>> SceneNotices = new List<KeyValuePair<string, CheckLevel>>();
        Timer _timer;

        public AppState State { get { return _s; } }
        public event Action Changed;
        public event Action<string, CheckLevel> Notice;

        void Raise() { Action a = Changed; if (a != null) a(); }
        void Say(string text, CheckLevel level) { Action<string, CheckLevel> a = Notice; if (a != null) a(text, level); }

        /// <summary>New snapshot with one change (the window must never see a state object change under its hands).</summary>
        void Set(Action<AppState> edit)
        {
            AppState o = _s, n = new AppState();
            n.Page = o.Page; n.Settings = o.Settings; n.Setup = o.Setup; n.SetupBusy = o.SetupBusy; n.GameFolders = o.GameFolders;
            n.Adapters = o.Adapters; n.AdapterId = o.AdapterId; n.AllNets = o.AllNets; n.MyIp = o.MyIp; n.Vlan = o.Vlan; n.Update = o.Update; n.Rooms = o.Rooms; n.RoomsBusy = o.RoomsBusy;
            n.Busy = o.Busy; n.Resume = o.Resume; n.Saves = o.Saves; n.Room = o.Room; n.MyId = o.MyId; n.IsHost = o.IsHost; n.Game = o.Game;
            n.CanStart = o.CanStart; n.StartHint = o.StartHint; n.RoomAddress = o.RoomAddress; n.CanResume = o.CanResume; n.ResumeSave = o.ResumeSave; n.Stats = o.Stats; n.StatsShow = o.StatsShow; n.Site = o.Site;
            edit(n);
            _s = n;
            Raise();
        }

        void Later(int ms, Action what)
        {
            _timer = new Timer(delegate { try { what(); } catch { } }, null, ms, Timeout.Infinite);
        }

        // ================================================================== data
        const string Me = "me00000000000000000000000000000a";

        /// <summary>A copy with everything that was chosen so far.</summary>
        static Settings Same(Settings o) { Settings n = new Settings(); foreach (System.Reflection.FieldInfo f in typeof(Settings).GetFields()) f.SetValue(n, f.GetValue(o)); return n; }
        static Settings MySettings()
        {
            Settings st = new Settings();
            st.ClientId = Me; st.Nickname = "Nam"; st.GameDir = @"C:\Program Files\XArena\AOE1HD"; st.AdapterId = "wifi";
            st.Display = DisplayMode.Full; st.GroupCode = "7K3F-9QX2";
            return st;
        }

        static AdapterInfo Adapter(string id, string name, string kind, string ip, bool virt, bool rec)
        {
            AdapterInfo a = new AdapterInfo();
            a.Id = id; a.Name = name; a.Kind = kind; a.Ip = ip; a.Mask = virt ? "255.0.0.0" : "255.255.255.0"; a.IsVirtualLan = virt; a.Recommended = rec;
            return a;
        }

        static VlanState Vlan(VlanPhase phase, string code, string ip, string error, params int[] peers)
        {
            VlanState v = new VlanState();
            v.Phase = phase; v.GroupCode = code; v.Ip = ip; v.Error = error; v.AdapterName = "ZeroTier One [ff1d3c7e2f4a5b01]"; v.Product = "ZeroTier One 1.16.2";
            foreach (int p in peers)        // > 0 = direct with that delay, < 0 = relayed
            {
                VlanPeer x = new VlanPeer();
                x.Ip = "29.44." + (10 + v.Peers.Count) + ".7"; x.LatencyMs = Math.Abs(p); x.Direct = p > 0;
                v.Peers.Add(x);
            }
            return v;
        }

        static CheckItem Item(string key, CheckLevel level, string title, string detail, bool fixable)
        {
            CheckItem c = new CheckItem();
            c.Key = key; c.Level = level; c.Title = title; c.Detail = detail; c.Fixable = fixable;
            return c;
        }

        static SetupReport Report(bool ok, bool lanOk)
        {
            SetupReport r = new SetupReport();
            r.Game = new GameInstall();
            r.Game.Dir = @"C:\Program Files\XArena\AOE1HD"; r.Game.Kind = GameKind.HD;
            GameVariant v = new GameVariant(); v.Kind = GameKind.HD; v.DataGroup = "n"; r.Game.Variants.Add(v);
            GameVariant v2 = new GameVariant(); v2.Kind = GameKind.HD; v2.DataGroup = "r"; r.Game.Variants.Add(v2);
            r.Items.Add(Item("game", CheckLevel.Ok, "Thư mục game dùng được", "Bản HD, 2 file chạy.", false));
            if (ok)
            {
                r.Items.Add(Item("directplay", CheckLevel.Ok, "DirectPlay đã bật", "Thành phần mạng của Windows mà game cần.", false));
                r.Items.Add(Item("firewall", CheckLevel.Ok, "Tường lửa đã mở cho game", "Game, dplaysvr và HLTPlay được phép nhận kết nối.", false));
            }
            else
            {
                r.Items.Add(Item("directplay", CheckLevel.Bad, "DirectPlay chưa bật", "Game cần thành phần này của Windows để chơi mạng. Bấm «Sửa giúp tôi» để bật.", true));
                r.Items.Add(Item("firewall", CheckLevel.Warn, "Tường lửa chưa cho phép", "Bạn bè có thể không vào được phòng của bạn. Không bắt buộc. Muốn cho phép thì bấm nút dưới đây.", false));
                r.Items[r.Items.Count - 1].Action = "firewall-allow";
            }
            r.Items.Add(Item("registry", CheckLevel.Ok, "Cài đặt mạng của game đúng", "Game sẽ dùng kết nối TCP/IP.", false));
            r.Items.Add(lanOk
                ? Item("lan", CheckLevel.Ok, "Có mạng LAN ảo", "Đang có mạng của nhóm.", false)
                : Item("lan", CheckLevel.Warn, "Chưa có mạng LAN ảo", "Anh em ở nhà khác sẽ không thấy phòng của bạn. Cài mạng của nhóm ở dưới.", false));
            r.CanPlay = true;
            return r;
        }

        static Member M(int seat, string nick, GameKind kind, bool ready, int ping, params string[] groups)
        {
            Member m = new Member();
            m.Id = seat == 1 ? Me : "m" + seat; m.Nickname = nick; m.Seat = seat; m.Online = true; m.Ready = ready; m.PingMs = ping;
            m.Ip = "29.44." + (9 + seat) + ".7";
            m.Status.Kind = kind; m.Status.SetupOk = true; m.Status.App = "0.3.3";
            if (groups.Length == 0) m.Status.DataGroups.Add("n");
            foreach (string g in groups) m.Status.DataGroups.Add(g);
            return m;
        }

        static MatchStats Numbers(int minutes, params string[] names)
        {
            MatchStats m = new MatchStats { MatchId = "m", Attempt = 1, TimeMs = minutes * 60000 + 17000, TakenUtc = Now.ToUniversalTime().AddMinutes(-3) };
            Random rnd = new Random(7); int n = minutes * 4 + 1;
            for (int i = 0; i < names.Length; i++)
            {
                bool won = i % 2 == 0; double grow = 1.0 + rnd.NextDouble() * .5, pop = 3; int fall = won ? n : n * (6 + rnd.Next(4)) / 10;
                PlayerStats p = new PlayerStats { Number = i + 1, Name = names[i], Color = i + 1, Civ = 1 + (i * 7 + minutes) % 16, Team = names.Length > 2 ? i % 2 + 1 : 0, Result = won ? 1 : 2, History = new byte[n] };
                for (int k = 0; k < n; k++)
                {
                    pop = k < fall ? Math.Min(190, pop + grow * (.4 + rnd.NextDouble() * 1.4)) : Math.Max(0, pop * .93 - 1);
                    p.History[k] = (byte)pop; p.PopulationHigh = Math.Max(p.PopulationHigh, (int)pop);
                }
                p.ToolMs = 420000 + rnd.Next(90000); p.BronzeMs = 800000 + rnd.Next(200000); if (won) p.IronMs = 1500000 + rnd.Next(300000);
                if (p.BronzeMs > m.TimeMs) p.BronzeMs = 0;
                if (p.IronMs > m.TimeMs) p.IronMs = 0;
                p.VillagersHigh = p.PopulationHigh * 4 / 10; p.Kills = minutes * rnd.Next(1, won ? 9 : 5) / 2; p.Losses = minutes * rnd.Next(1, won ? 4 : 9) / 2; p.Razings = rnd.Next(12);
                p.Techs = 6 + rnd.Next(30); p.Gold = rnd.Next(9000); p.Score = 300 + rnd.Next(1500);
                m.Players.Add(p);
            }
            return m;
        }

        static ChatLine Chat(int minAgo, string from, string text)
        {
            ChatLine c = new ChatLine();
            c.TimeUtc = Now.ToUniversalTime().AddMinutes(-minAgo); c.From = from; c.Text = text; c.System = from == null;
            return c;
        }

        static MatchRecord Match(params string[] names)
        {
            MatchRecord r = new MatchRecord();
            r.MatchId = "1a2b3c4d"; r.RoomName = "Phòng của Nam"; r.StartedUtc = Now.ToUniversalTime().AddHours(-25); r.DataGroup = "n"; r.Attempt = 1;
            for (int i = 0; i < names.Length; i++)
            {
                SavePlayer p = new SavePlayer();
                p.Number = i + 1; p.Nickname = names[i]; p.MemberId = i == 0 ? Me : "m" + (i + 1);
                p.Color = i / 2 + (i % 2 == 0 ? 1 : 5); p.Civ = StatsRules.CivName(1 + (i * 7 + 4) % 16); p.Team = i % 2 + 1;
                r.Players.Add(p);
            }
            return r;
        }

        static SaveInfo Save(int clockMs, int minAgo, MatchRecord match)
        {
            SaveInfo s = new SaveInfo();
            s.Hash = "h" + clockMs; s.MatchId = match.MatchId; s.Attempt = 1; s.Kind = GameKind.HD; s.WorldTimeMs = clockMs;
            s.WrittenUtc = Now.ToUniversalTime().AddMinutes(-minAgo); s.Size = 512000; s.Match = match;
            return s;
        }

        static RoomInfo Room(string name, string host, int players, RoomPhase phase, MatchMode mode, int ping, GameKind kind, string group, string ip = "29.44.10.7")
        {
            RoomInfo r = new RoomInfo();
            r.RoomId = name; r.Name = name; r.HostName = host; r.HostIp = ip; r.Port = 47800; r.Players = players; r.MaxPlayers = 8;
            r.Phase = phase; r.Mode = mode; r.PingMs = ping; r.HostKind = kind; r.DataGroup = group;
            return r;
        }

        static readonly string[] Four = { "Nam", "Tùng", "Hải", "Dũng" };
        static readonly string[] Eight = { "Nam", "Tùng", "Hải Phòng Kỵ Binh 1998", "Dũng", "Quân", "Sơn Tùng MTP Fan Cứng", "Minh", "Bảo" };

        static RoomState NewRoom(int members)
        {
            RoomState r = new RoomState();
            r.RoomId = "r1"; r.RoomName = "Phòng của Nam"; r.HostId = Me; r.DataGroup = "n"; r.Mode = MatchMode.New; r.Phase = RoomPhase.Waiting;
            int[] ping = { 0, 23, 41, 96, 18, 205, 37, 64 };
            GameKind[] kinds = { GameKind.HD, GameKind.HD, GameKind.R2R, GameKind.HD, GameKind.R2R, GameKind.HD, GameKind.HD, GameKind.R2R };
            for (int i = 0; i < members; i++)
                r.Members.Add(M(i + 1, members > 4 ? Eight[i] : Four[i], kinds[i], false, ping[i]));
            r.Chat.Add(Chat(6, null, "Nam đã tạo phòng."));
            if (members > 1) r.Chat.Add(Chat(5, null, "Tùng đã vào phòng."));
            if (members > 2)
            {
                r.Chat.Add(Chat(4, "Tùng", "vào hết chưa mấy ông"));
                r.Chat.Add(Chat(4, "Hải", "đợi tí pha ấm trà"));
                r.Chat.Add(Chat(3, "Nam", "4 người thì 2 đánh 2, tôi với Dũng một phe nhé"));
                r.Chat.Add(Chat(2, "Dũng", "ok, đừng chọn Yamato nữa đấy"));
            }
            return r;
        }

        void Base(Page page)
        {
            _s.Page = page;
            _s.Settings = MySettings();
            _s.SaveDir = @"D:\HLTPlay\Luu";
            _s.MyId = Me;
            _s.Setup = Report(true, true);
            _s.GameFolders = new List<string> { @"C:\Program Files\XArena\AOE1HD", @"C:\Program Files (x86)\GPlay\Games\AoE", @"E:\Game\Age of Empires" };
            _s.Adapters = new List<AdapterInfo> { Adapter("zt", "ZeroTier One [ff1d3c7e2f4a5b01]", "Mạng của nhóm", "29.44.9.7", true, true), Adapter("wifi", "Wi-Fi", "Wi-Fi", "192.168.1.20", false, false) };
            _s.AdapterId = "zt";
            _s.MyIp = "29.44.9.7";
            _s.Vlan = Vlan(VlanPhase.Ready, "7K3F-9QX2", "29.44.9.7", null, 21, 38, -140);
        }

        void NoVlanNet(VlanState v)
        {
            _s.Adapters = new List<AdapterInfo> { Adapter("wifi", "Wi-Fi", "Wi-Fi", "192.168.1.20", false, true) };
            _s.AdapterId = "wifi"; _s.MyIp = "192.168.1.20";
            _s.Vlan = v;
            _s.Setup = Report(true, false);
        }

        void InRoom(RoomState r, bool host)
        {
            _s.Page = Page.Room; _s.Room = r; _s.IsHost = host; _s.RoomAddress = host ? "29.44.9.7" : "29.44.9.12";
            if (!host) { r.HostId = "m2"; _s.Saves = new List<SaveInfo>(); }
            _s.Game = new GameStatus();
        }

        static void Load(RoomState r, SaveInfo save, bool assign)
        {
            r.Mode = MatchMode.Load; r.Save = save;
            if (assign) for (int i = 0; i < r.Members.Count; i++) r.Members[i].SavePlayer = i + 1;
        }

        static void Running(RoomState r, RoomPhase phase, GamePhase game, int clock)
        {
            r.Phase = phase;
            r.Plan = new MatchPlan(); if (r.Mode == MatchMode.New) foreach (Member q in r.Members) r.Plan.Colours.Add(MatchRules.ColourOfSeat(q.Seat));
            r.Plan.MatchId = "1a2b3c4d"; r.Plan.Attempt = 1; r.Plan.Mode = r.Mode; r.Plan.Save = r.Save;
            foreach (Member m in r.Members)
            {
                r.Plan.Order.Add(m.Id);
                m.Ready = true; m.Status.Game = game; m.Status.WorldTimeMs = clock;
                if (game == GamePhase.Playing || game == GamePhase.Paused) m.Status.WorldPlayer = m.Seat;
            }
        }

        GameStatus MyGame(GamePhase phase, int clock, params int[] saves)
        {
            GameStatus g = new GameStatus();
            g.Phase = phase; g.WorldTimeMs = clock; g.WorldPlayer = 1;
            foreach (int t in saves) { SaveStamp st = new SaveStamp(); st.File = "lan_1a2b3c4d_01_0.gmx"; st.WorldTimeMs = t; g.Saves.Add(st); }
            return g;
        }

        // ================================================================== scenes
        public static FakeApp Scene(string name)
        {
            FakeApp a = new FakeApp();
            a.Build(name.StartsWith("noel-", StringComparison.Ordinal) ? name.Substring(5) : name);        // the same scene around Christmas
            return a;
        }

        void Build(string name)
        {
            MatchRecord m4 = Match(Four), m8 = Match(Eight);
            SaveInfo s4 = Save(1470000, 1385, m4), s8 = Save(2715000, 1385, m8);
            Base(Page.Home);
            _s.Saves = new List<SaveInfo> { s4, Save(1440000, 1386, m4), Save(1410000, 1386, m4) };
            RoomState r;
            switch (name)
            {
                case "setup-first":
                    _s.Page = Page.Setup; _s.Settings = new Settings(); _s.Settings.ClientId = Me; _s.Setup = null;
                    NoVlanNet(Vlan(VlanPhase.Unknown, null, null, null)); _s.Setup = null;
                    break;
                case "setup-problems":
                    _s.Page = Page.Setup; Crowded = true;
                    NoVlanNet(Vlan(VlanPhase.NotInstalled, null, null, null));
                    _s.Setup = Report(false, false);
                    break;
                case "setup-ddraw":
                    _s.Settings.UseDdraw = true; goto case "setup-ok";
                case "setup-ip6":
                    _s.Settings.Ip6Mode = 2; _s.Ip6Note = "IPv6 đã bật. Mạng nhóm cần 1 đến 2 phút mới dùng được nó."; goto case "setup-ok";
                case "setup-low":
                case "setup-ok":
                    if (name == "setup-low") _s.Settings.AutoCarry = true;
                    _s.PathMissing = true;
                    _s.Page = Page.Setup;
                    break;

                case "invite-ask":
                    _s.People = Others(); _s.InviteAsk = new RoomInvite { Key = "k", FromId = "p1", FromName = "Tùng", RoomName = "Phòng của Tùng", Players = 3 }; break;
                case "help-cnc": case "help-xarena": case "help-slow":
                    _s.HelpAsk = GameHelp.Question(name == "help-cnc" ? "cnc" : name == "help-xarena" ? "xarena" : "borderless"); goto case "home-rooms";
                case "home-rooms":
                case "nhom-ready":
                    _s.AllNets = true; Crowded = name == "home-rooms"; Scaled = name == "home-rooms"; _s.People = Others(); _s.Quiet = new List<string> { "Khánh", "" };
                    _s.Rooms = new List<RoomInfo>
                    {
                        Room("Phòng của Tùng", "Tùng", 3, RoomPhase.Waiting, MatchMode.New, 23, GameKind.HD, "n"),
                        Room("Đánh tiếp trận hôm qua nhé anh em ơi vào nhanh", "Hải Phòng Kỵ Binh 1998", 6, RoomPhase.Waiting, MatchMode.Load, 96, GameKind.R2R, "n"),
                        Room("Phòng nhà", "Bình", 2, RoomPhase.Waiting, MatchMode.New, 2, GameKind.HD, "n", "192.168.1.31"),
                        Room("4vs4 Choson", "Quân", 8, RoomPhase.Playing, MatchMode.New, 41, GameKind.HD, "r"),
                        Room("Phòng của Bảo", "Bảo", 4, RoomPhase.Interrupted, MatchMode.Load, 212, GameKind.HD, "a")
                    };
                    break;
                case "home-resume":
                    _s.Resume = s4;
                    _s.Vlan = Vlan(VlanPhase.Ready, "7K3F-9QX2", "29.44.9.7", null);
                    _s.Rooms = new List<RoomInfo> { Room("Phòng của Tùng", "Tùng", 3, RoomPhase.Waiting, MatchMode.New, 23, GameKind.HD, "n") };
                    break;
                case "home-empty":
                    Crowded = true;
                    _s.Vlan = Vlan(VlanPhase.Ready, "7K3F-9QX2", "29.44.9.7", null, 21);
                    break;
                case "home-busy":
                    _s.Busy = "Đang vào phòng của Tùng…";
                    _s.Rooms = new List<RoomInfo> { Room("Phòng của Tùng", "Tùng", 3, RoomPhase.Waiting, MatchMode.New, 23, GameKind.HD, "n") };
                    break;
                case "home-notices":
                    _s.Rooms = new List<RoomInfo> { Room("Phòng của Tùng", "Tùng", 3, RoomPhase.Waiting, MatchMode.New, 23, GameKind.HD, "n") };
                    SceneNotices.Add(new KeyValuePair<string, CheckLevel>("Đã chép mã nhóm 7K3F-9QX2. Dán vào Zalo gửi anh em.", CheckLevel.Ok));
                    SceneNotices.Add(new KeyValuePair<string, CheckLevel>("Phòng của Bảo đã đủ 8 người. Chờ có người ra hoặc vào phòng khác.", CheckLevel.Warn));
                    SceneNotices.Add(new KeyValuePair<string, CheckLevel>("Không vào được phòng ở 29.44.12.7: máy đó không trả lời. Hỏi chủ phòng xem đã mở phòng chưa, rồi thử lại.", CheckLevel.Bad));
                    break;

                case "nhom-not-installed": NoVlanNet(Vlan(VlanPhase.NotInstalled, null, null, null)); break;
                case "nhom-installing": NoVlanNet(Vlan(VlanPhase.Installing, null, null, null)); break;
                case "nhom-service-down": NoVlanNet(Vlan(VlanPhase.ServiceDown, "7K3F-9QX2", null, null)); break;
                case "nhom-no-group": NoVlanNet(Vlan(VlanPhase.NoGroup, null, null, null)); break;
                case "nhom-enter-code": NoVlanNet(Vlan(VlanPhase.NoGroup, null, null, null)); ClickText = "Nhập mã nhóm"; break;
                case "nhom-connecting": NoVlanNet(Vlan(VlanPhase.Connecting, "7K3F-9QX2", null, null)); _s.Vlan.Step = VlanStep.Card; _s.Vlan.SinceUtc = Now.ToUniversalTime(); break;
                case "nhom-moving": NoVlanNet(Vlan(VlanPhase.Connecting, "7K3F-9QX2", null, null)); _s.Vlan.Step = VlanStep.Windows; _s.Vlan.Leaves = true; _s.Vlan.UsualMs = 97000; _s.Vlan.SinceUtc = Now.ToUniversalTime(); break;
                case "nhom-failed":
                    NoVlanNet(Vlan(VlanPhase.Failed, "7K3F-9QX2", null, "Không nối được vào nhóm vì máy đang mất Internet. Kiểm tra Wi-Fi rồi bấm «Thử lại»."));
                    break;
                case "home-no-vlan":
                    _s.Vlan = null;
                    _s.Adapters = new List<AdapterInfo> { Adapter("rad", "Radmin VPN", "Radmin VPN", "26.113.42.7", true, true), Adapter("wifi", "Wi-Fi", "Wi-Fi", "192.168.1.20", false, false) };
                    _s.AdapterId = "rad"; _s.MyIp = "26.113.42.7";
                    break;

                case "room-invite":
                case "room-new-host":
                    r = NewRoom(4); r.Members[0].Ready = true; r.Members[1].Ready = true; r.Members[3].Ready = true;
                    InRoom(r, true); Crowded = true; _s.People = Others();
                    _s.CanStart = true; _s.StartHint = "Bấm Bắt đầu: game mở trên máy của cả 4 người và tự vào chung một phòng trong game. Chọn quân và bản đồ ở đó.";
                    if (name == "room-invite")
                    {
                        ClickText = "OpenInvite"; string[] more = { "Long", "Đức Anh", "Sơn", "Tuấn Kiệt", "Phúc", "Minh" };
                        for (int i = 0; i < more.Length; i++) _s.People.Add(new Person { Id = "q" + i, Nickname = more[i], State = PersonState.Free, Invite = i == 1 ? "lost" : null });
                    }
                    break;
                case "ip6-ask":
                    r = NewRoom(5); InRoom(r, false); _s.Ip6Ask = r.Members[1].Nickname + ", " + r.Members[3].Nickname;
                    break;
                case "link-ask":
                case "link-pick":
                case "link-warn":
                    r = NewRoom(5); InRoom(r, name == "link-pick"); Crowded = true;
                    foreach (Member m in r.Members) m.Id += "-member";
                    r.HostId += "-member"; _s.MyId += "-member";
                    Ways(r, 1, 3, 262); string a = LinkRules.Short(r.Members[1].Id), b = LinkRules.Short(r.Members[3].Id);
                    int mid = 0; for (int i = 0; i < 5; i++) if (r.Members[i].Id == _s.MyId) mid = i;
                    if (mid == 1 || mid == 3) { Ways(r, 2, 4, 262); a = LinkRules.Short(r.Members[2].Id); b = LinkRules.Short(r.Members[4].Id); }
                    if (name == "link-ask") r.Via = a + ">" + LinkRules.Short(_s.MyId) + ">" + b + ":q";
                    if (name == "link-pick") r.Via = a + ">" + LinkRules.Short(r.Members[mid == 2 ? 0 : 2].Id) + ">" + b + ":n";
                    _s.DetourAsk = LinkRules.AskFor(r, _s.MyId); _s.LinkWarn = LinkRules.Warning(r);
                    break;
                case "net-map-8": case "net-map-one": case "net-map-pick": case "net-map-via": case "net-map-why": case "net-map-log": case "net-map-4": case "net-map-2": case "net-map-1":
                    int many = name == "net-map-4" ? 5 : name == "net-map-2" ? 2 : name == "net-map-1" ? 1 : 8;
                    r = NewRoom(many); InRoom(r, true); ClickText = "OpenMap"; Crowded = many == 8;
                    foreach (Member m in r.Members) m.Id += "-member";
                    r.HostId += "-member"; _s.MyId += "-member";
                    Ways(r, 1, 3, 262); NetMap.PicturePair = null; NetMap.PictureFocus = name == "net-map-one" ? 3 : -1;
                    if (many == 5) { r.Members[4].Online = false; LinkReport q = LinkReport.Read(r.Members[1].Status.Links); q.Lines[LinkRules.Short(r.Members[2].Id)].Loss = 8; q.Lines[LinkRules.Short(r.Members[0].Id)].Way = 'v'; r.Members[1].Status.Links = q.Write(); }
                    if (name == "net-map-pick" || name == "net-map-via")
                    {
                        string u = LinkRules.Short(r.Members[1].Id), v = LinkRules.Short(r.Members[3].Id), z = LinkRules.Short(r.Members[2].Id); if (string.CompareOrdinal(u, v) > 0) { string t = u; u = v; v = t; }
                        r.Via = u + ">" + z + ">" + v + (name == "net-map-pick" ? ":n" : ":y"); _s.DetourAsk = LinkRules.AskFor(r, _s.MyId); _s.LinkWarn = LinkRules.Warning(r);
                        if (name == "net-map-via") { NetMap.PicturePair = new[] { r.Members[1].Id, r.Members[3].Id }; foreach (int e in new[] { 1, 3 }) { LinkReport q = LinkReport.Read(r.Members[e].Status.Links); LinkReport.LinkLine g = q.Lines[LinkRules.Short(r.Members[4 - e].Id)]; g.Ms = 61; g.Way = 'v'; r.Members[e].Status.Links = q.Write(); } }
                    }
                    if (many == 2) Ways(r, 0, 1, 31);
                    NetMap.PictureLog = name == "net-map-log";
                    if (name == "net-map-why" || name == "net-map-log")
                    {
                        for (int i = 0; i < 8; i++)
                        {
                            LinkReport q = LinkReport.Read(r.Members[i].Status.Links); q.Net = i == 1 ? "kw" : i == 3 ? "kn" : i == 5 ? "kh6" : "kup6"; q.Auto = i == 2;
                            foreach (int o in new[] { 0, 2, 3 }) { LinkReport.LinkLine g; if (i == 1 && q.Lines.TryGetValue(LinkRules.Short(r.Members[o].Id), out g)) { g.Way = 'r'; g.Ms = 174; } if (i == o && q.Lines.TryGetValue(LinkRules.Short(r.Members[1].Id), out g)) { g.Way = 'r'; g.Ms = 174; } }
                            r.Members[i].Status.Links = q.Write();
                        }
                        NetMap.PicturePair = new[] { r.Members[1].Id, r.Members[3].Id };
                        if (name == "net-map-log")
                        {
                            LinkDiary l = new LinkDiary(null, delegate { }); DateTime t = Now.ToUniversalTime(); l.Step(r, t.AddMinutes(-9)); for (int i = 0; i < 70; i++) l.Step(r, t.AddMinutes(-9).AddSeconds(i));
                            string u = LinkRules.Short(r.Members[1].Id), v = LinkRules.Short(r.Members[3].Id), z = LinkRules.Short(r.Members[2].Id); if (string.CompareOrdinal(u, v) > 0) { string x = u; u = v; v = x; }
                            r.Via = u + ">" + z + ">" + v + ":t"; l.Step(r, t.AddMinutes(-6)); _s.NetLog = l.All;
                        }
                    }
                    break;
                case "history":
                case "history-empty":
                    r = NewRoom(4); InRoom(r, true); ClickText = "StatsBtn";
                    if (name == "history-empty") break;
                    _s.Site = new SiteState { On = true, Linked = true, Host = "c.example.com", Text = "Đã nối c.example.com. Trận 4v4 tự gửi khi kết thúc." };
                    for (int i = 0; i < 9; i++)
                    {
                        MatchStats h = i < 5 ? Numbers(24 + i * 5, "Nam", "Tung_Beo", "Hai", "BaoBao_2001", "Long", "Quan", "Duc", "ThanhConKaka12") : Numbers(9 + i, "Nam", "Tung");
                        h.MatchId = "m" + i; h.Players[0].Id = PlayerId; h.TakenUtc = Now.ToUniversalTime().AddMinutes(-40 * i - (i < 5 ? 5 : 1500));
                        if (i == 2 || i == 7) foreach (PlayerStats p in h.Players) p.Result = 3 - p.Result;
                        if (i == 8) foreach (PlayerStats p in h.Players) p.Kills = 0;
                        _history.Add(h);
                    }
                    break;
                case "stats-8":
                case "stats-hover":
                case "stats-2":
                    r = NewRoom(4); InRoom(r, true); Crowded = name == "stats-8";
                    _s.CanStart = true; _s.StartHint = "Đủ người thì bấm Bắt đầu.";
                    _s.Stats = name != "stats-2" ? Numbers(45, "Nam", "Tung_Beo", "Hai", "BaoBao_2001", "Long", "Quan", "Duc", "ThanhConKaka12") : Numbers(9, "Nam", "Tung");
                    _s.StatsShow = 1; StatsView.PictureSample = name == "stats-hover" ? 122 : -1;
                    break;
                case "room-new-guest":
                    r = NewRoom(4); foreach (Member m in r.Members) m.Ready = true;
                    InRoom(r, false);
                    _s.StartHint = "Chờ Tùng bấm Bắt đầu.";
                    break;
                case "room-load-host":
                    r = NewRoom(8); Load(r, s8, true); Crowded = true; Scaled = true;
                    for (int i = 0; i < 8; i++) r.Members[i].Ready = i != 5 && i != 2;
                    r.Members[6].SavePlayer = 0; r.Members[6].Nickname = "Khách mới";
                    InRoom(r, true);
                    _s.Saves = new List<SaveInfo> { s8, Save(2685000, 1386, m8) };
                    _s.StartHint = "Chưa ai cầm quân số 4 (Minh). Kéo Khách mới vào chỗ của Minh hoặc chờ Minh vào phòng.";
                    break;
                case "room-load-guest":
                    r = NewRoom(4); Load(r, s4, true); foreach (Member m in r.Members) m.Ready = true;
                    InRoom(r, false);
                    _s.StartHint = "Chờ Tùng bấm Bắt đầu.";
                    break;
                case "room-problems":
                    r = NewRoom(4); r.DataGroup = "a";
                    r.Members[0].Status.DataGroups = new List<string> { "n", "a" }; r.Members[1].Status.DataGroups = new List<string> { "n", "a" };
                    r.Members[2].Status.DataGroups = new List<string> { "n" }; r.Members[3].Status.DataGroups = new List<string> { "a" };
                    r.Members[3].Status.SetupOk = false; r.Members[3].Status.SetupProblem = "DirectPlay chưa bật. Dũng mở Cài đặt và bấm «Sửa giúp tôi».";
                    r.Members[1].Online = false; r.Members[0].Ready = true;
                    InRoom(r, true);
                    _s.StartHint = "Chưa bắt đầu được: Hải thiếu bộ dữ liệu của phòng, máy của Dũng chưa cài xong, Tùng mất kết nối.";
                    break;

                case "room-preparing":
                    r = NewRoom(4); Running(r, RoomPhase.Preparing, GamePhase.Menu, 0);
                    r.Members[0].Status.Game = GamePhase.InLobby; r.Members[0].Status.Step = "Đã mở phòng trong game";
                    r.Members[1].Status.Game = GamePhase.Joining; r.Members[1].Status.Step = "Đang vào phòng trong game…";
                    r.Members[2].Status.Game = GamePhase.WaitingTurn; r.Members[3].Status.Game = GamePhase.Starting;
                    InRoom(r, true); _s.Game = MyGame(GamePhase.InLobby, 0);
                    break;
                case "room-lobby":
                    r = NewRoom(4); Running(r, RoomPhase.Preparing, GamePhase.InLobby, 0);
                    InRoom(r, false); _s.Game = MyGame(GamePhase.InLobby, 0);
                    break;
                case "room-playing":
                    r = NewRoom(4); Running(r, RoomPhase.Playing, GamePhase.Playing, 754000);
                    InRoom(r, true); _s.Game = MyGame(GamePhase.Playing, 754000, 690000, 720000, 750000);
                    break;
                case "room-paused-load":
                    r = NewRoom(4); Load(r, s4, true); Running(r, RoomPhase.Playing, GamePhase.Paused, 1470000);
                    InRoom(r, false); _s.Game = MyGame(GamePhase.Paused, 1470000);
                    break;

                case "room-interrupted-host":
                case "room-interrupted-guest":
                case "room-leave-question":
                    r = NewRoom(4); Running(r, RoomPhase.Interrupted, GamePhase.Playing, 760000);
                    r.Plan.Mode = MatchMode.New;
                    r.PhaseNote = "Tùng mất kết nối ở phút 12:40. Trận đang đứng chờ.";
                    r.Members[1].Online = false; r.Members[1].Ready = false; r.Members[1].Status.Game = GamePhase.None;
                    foreach (Member m in r.Members) { m.Ready = false; m.Status.DropAtMs = 760000; }
                    r.Chat.Add(Chat(0, null, "Tùng mất kết nối ở phút 12:40."));
                    r.Chat.Add(Chat(0, "Hải", "lại rớt mạng à, đợi nó vào"));
                    InRoom(r, name != "room-interrupted-guest"); Crowded = name == "room-interrupted-host";
                    _s.Game = MyGame(GamePhase.Playing, 760000, 690000, 720000, 750000); _s.Game.DropAtMs = 760000;
                    _s.ResumeSave = Save(750000, 0, m4); _s.CanResume = true;
                    _s.StartHint = name == "room-interrupted-guest" ? "Chờ Tùng vào lại, rồi chủ phòng cho cả phòng chơi tiếp." : "Chờ Tùng vào lại phòng rồi bấm chơi tiếp. Không chờ được thì mời Tùng ra.";
                    if (name == "room-leave-question") ClickText = "Leave";
                    break;
            }
        }

        // ================================================================== a little life, for trying the window by hand
        public void SetNickname(string name) { Set(delegate(AppState s) { Settings st = Same(s.Settings); st.Nickname = name; s.Settings = st; }); }
        public void SetGameDir(string dir) { Set(delegate(AppState s) { Settings st = Same(s.Settings); st.GameDir = dir; s.Settings = st; s.Setup = Report(true, s.Vlan != null && s.Vlan.Phase == VlanPhase.Ready); }); }
        public void SetSaveDir(string dir) { Set(delegate(AppState s) { s.SaveDir = dir; }); }
        public void SetAdapter(string adapterId) { Set(delegate(AppState s) { s.AllNets = adapterId == "*"; if (!s.AllNets) s.AdapterId = adapterId; foreach (AdapterInfo a in s.Adapters) if (a.Id == adapterId) s.MyIp = a.Ip; }); }
        public void SetCloseQuits(bool quits) { Set(delegate(AppState s) { Settings st = Same(s.Settings); st.CloseQuits = quits; s.Settings = st; }); }
        public void TrayTold() { }
        public void SetPlainLook(bool plain) { Set(delegate(AppState s) { Settings st = Same(s.Settings); st.PlainLook = plain; s.Settings = st; }); }
        public void SetLanguage(string code) { Set(delegate(AppState s) { s.Settings.Language = code; }); }
        public void WindowHidden(bool hidden) { }
        public void SetDisplay(DisplayMode mode) { Set(delegate(AppState s) { Settings st = Same(s.Settings); st.Display = mode; s.Settings = st; }); }
        public void RecheckSetup() { Set(delegate(AppState s) { s.SetupBusy = true; }); Later(900, delegate { Set(delegate(AppState s) { s.SetupBusy = false; }); }); }
        public void FixSetup() { Set(delegate(AppState s) { s.SetupBusy = true; }); Later(1500, delegate { Set(delegate(AppState s) { s.SetupBusy = false; s.Setup = Report(true, false); }); Say("Đã sửa xong. Máy sẵn sàng để chơi.", CheckLevel.Ok); }); }
        public void GoHome() { Set(delegate(AppState s) { s.Page = Page.Home; }); }
        public void OpenSetup() { Set(delegate(AppState s) { s.Page = Page.Setup; }); }
        public void RefreshRooms() { Set(delegate(AppState s) { s.RoomsBusy = true; }); Later(1200, delegate { Set(delegate(AppState s) { s.RoomsBusy = false; }); }); }
        public void CreateRoom(string name)
        {
            Set(delegate(AppState s) { RoomState r = NewRoom(1); r.RoomName = name; r.Members[0].Nickname = s.Settings.Nickname; s.Room = r; s.IsHost = true; s.Page = Page.Room; s.Game = new GameStatus(); s.CanStart = true; s.StartHint = "Phòng mới có mình bạn, vẫn vào được để thử game."; });
        }
        public void JoinRoom(RoomInfo room)
        {
            Set(delegate(AppState s) { s.Busy = "Đang vào " + room.Name + "…"; });
            Later(900, delegate { Set(delegate(AppState s) { s.Busy = null; RoomState r = NewRoom(4); r.RoomName = room.Name; r.HostId = "m2"; r.Mode = room.Mode; s.Room = r; s.IsHost = false; s.Page = Page.Room; s.Game = new GameStatus(); }); });
        }
        public void JoinByIp(string ip) { Say("Không vào được phòng ở " + ip + ": máy đó không trả lời. Hỏi chủ phòng xem đã mở phòng chưa, rồi thử lại.", CheckLevel.Bad); }
        public void OpenRoomForResume()
        {
            Set(delegate(AppState s) { RoomState r = NewRoom(1); Load(r, s.Resume, true); s.Room = r; s.IsHost = true; s.Page = Page.Room; s.Game = new GameStatus(); });
        }
        public void LeaveRoom() { Set(delegate(AppState s) { s.Room = null; s.Page = Page.Home; }); }
        public void SendChat(string text)
        {
            Set(delegate(AppState s) { if (s.Room == null) return; ChatLine c = new ChatLine(); c.TimeUtc = DateTime.UtcNow; c.From = s.Settings.Nickname; c.Text = text; s.Room.Chat.Add(c); });
        }
        public void SetMode(MatchMode mode) { Set(delegate(AppState s) { if (s.Room == null) return; s.Room.Mode = mode; if (mode == MatchMode.New) s.Room.Save = null; }); }
        public void ChooseSave(string saveHash) { Set(delegate(AppState s) { if (s.Room == null) return; foreach (SaveInfo x in s.Saves) if (x.Hash == saveHash) s.Room.Save = x; }); }
        public void SetDataGroup(string group) { Set(delegate(AppState s) { if (s.Room != null) s.Room.DataGroup = group; }); }
        public void AssignSavePlayer(string memberId, int number)
        {
            Set(delegate(AppState s)
            {
                if (s.Room == null) return;
                Member m = Ui.FindMember(s.Room, memberId);
                if (m == null) return;
                foreach (Member o in s.Room.Members) if (o.SavePlayer == number) o.SavePlayer = m.SavePlayer;
                m.SavePlayer = number;
            });
        }
        public void MoveMember(string memberId, int seat)
        {
            Set(delegate(AppState s)
            {
                Member m = s.Room == null ? null : Ui.FindMember(s.Room, memberId);
                if (m == null) return;
                foreach (Member x in s.Room.Members) if (x.Seat == seat) x.Seat = m.Seat;
                m.Seat = seat;
                foreach (Member x in s.Room.Members) if (x.Seat == 1) s.Room.HostId = x.Id;
                s.IsHost = s.Room.HostId == s.MyId;
            });
        }
        public void Kick(string memberId) { Set(delegate(AppState s) { if (s.Room == null) return; Member m = Ui.FindMember(s.Room, memberId); if (m != null) s.Room.Members.Remove(m); }); }
        public void StartMatch() { Say("Bản thử giao diện: không có game thật để vào trận.", CheckLevel.Warn); }
        public void AbortStart() { Set(delegate(AppState s) { if (s.Room != null) s.Room.Phase = RoomPhase.Waiting; }); }
        public void ResumeAfterDrop() { Set(delegate(AppState s) { if (s.Room == null || s.ResumeSave == null) return; Load(s.Room, s.ResumeSave, true); foreach (Member m in s.Room.Members) if (m.Online) m.Ready = true; }); }
        public void PlayOnAfterDrop() { }
        public void CheckUpdate() { }
        public void SaveNow() { Say("Đã lưu thêm một bản.", CheckLevel.Ok); }
        public void SetPaused(bool paused) { Set(delegate(AppState s) { if (s.Game == null) return; GameStatus g = MyGame(paused ? GamePhase.Paused : GamePhase.Playing, s.Game.WorldTimeMs); s.Game = g; }); }
        public void ShowGame() { Say("Bản thử giao diện: không có cửa sổ game.", CheckLevel.Warn); }
        public void CloseGame() { }

        /// <summary>Everybody reaches everybody well, only this pair goes over a far server.</summary>
        static void Ways(RoomState r, int x, int y, int ms)
        {
            for (int i = 0; i < r.Members.Count; i++)
            {
                LinkReport l = new LinkReport { Port = 47803, Path = true };
                for (int j = 0; j < r.Members.Count; j++)
                    if (j != i) { bool bad = (i == x && j == y) || (i == y && j == x); l.Lines[LinkRules.Short(r.Members[j].Id)] = new LinkReport.LinkLine { Ms = bad ? ms : 14 + 6 * (i + j), Way = bad ? 'r' : 'd' }; }
                r.Members[i].Status.Links = l.Write();
            }
        }
        static List<Person> Others()
        {
            return new List<Person> { new Person { Id = "p1", Nickname = "Tùng", State = PersonState.Free }, new Person { Id = "p2", Nickname = "Hải Phòng Kỵ Binh 1998", State = PersonState.InRoom, RoomName = "4vs4 Choson", RoomId = "zz" },
                new Person { Id = "p3", Nickname = "Quân", State = PersonState.Free, Invite = "got" }, new Person { Id = "p4", Nickname = "Bảo", State = PersonState.Playing }, new Person { Id = "p5", Nickname = "Cường", State = PersonState.Free, Invite = "no" } };
        }
        public void Invite(string id) { Set(delegate(AppState s) { List<Person> l = CoreUtil.Copy(s.People); foreach (Person p in l) if (p.Id == id) p.Invite = "got"; s.People = l; }); }
        public void AnswerInvite(string key, bool yes) { Set(delegate(AppState s) { s.InviteAsk = null; }); }
        public void SetIp6(int mode) { Set(delegate(AppState s) { s.Ip6Ask = null; if (mode < 1) return; Settings st = Same(s.Settings); st.Ip6Mode = mode; s.Settings = st; }); }
        public void SetAutoCarry(bool on) { Set(delegate(AppState s) { Settings st = Same(s.Settings); st.AutoCarry = on; s.Settings = st; }); }
        public void InstallPath() { Set(delegate(AppState s) { s.PathMissing = false; }); }
        public void AnswerHelp(string key, bool yes) { Set(delegate(AppState s) { s.HelpAsk = null; }); }
        public void RemoveDdraw() { Say("Bản thử giao diện: không có gì để gỡ.", CheckLevel.Warn); }
        public void AnswerDetour(string key, bool yes) { Set(delegate(AppState s) { s.DetourAsk = null; }); }
        public void SetDetour(string a, string b, string over)
        {
            Set(delegate(AppState s) { s.DetourAsk = null; s.Room.Via = new DetourPlanner().Set(s.Room, a, b, over); });
        }
        public void PickDetour(string key, string member) { Set(delegate(AppState s) { s.DetourAsk = null; }); }

        public void InstallVlan()
        {
            Set(delegate(AppState s) { s.Vlan = Vlan(VlanPhase.Installing, null, null, null); });
            Later(1800, delegate { Set(delegate(AppState s) { s.Vlan = Vlan(VlanPhase.NoGroup, null, null, null); }); });
        }
        public void NewGroup() { SetGroupCode("4M8T-W2RD"); }
        public void SetGroupCode(string code)
        {
            string c = code.Trim().ToUpperInvariant();
            if (c.Replace("-", "").Replace(" ", "").Length != 8) { Say("Mã nhóm phải có 8 chữ và số, ví dụ 7K3F-9QX2. Xem lại mã anh em gửi.", CheckLevel.Warn); return; }
            Set(delegate(AppState s) { s.Vlan = Vlan(VlanPhase.Connecting, c, null, null); });
            Later(1800, delegate { Set(delegate(AppState s) { s.Vlan = Vlan(VlanPhase.Ready, c, "29.44.9.7", null); }); });
        }
        public void RemoveVlan() { Set(delegate(AppState s) { s.Vlan = Vlan(VlanPhase.NotInstalled, null, null, null); }); }
        public void AllowFirewall() { FixSetup(); }
        public void TurnOnFirewall() { FixSetup(); }
        public void InstallUpdate() { Say("Bản thử giao diện: không cập nhật.", CheckLevel.Warn); }
        public event Action ExitWanted { add { } remove { } }
        public void ReconnectVlan()
        {
            string c = _s.Vlan != null ? _s.Vlan.GroupCode : null;
            if (c == null) { Set(delegate(AppState s) { s.Vlan = Vlan(VlanPhase.NoGroup, null, null, null); }); return; }
            SetGroupCode(c);
        }
    }
}
#endif
