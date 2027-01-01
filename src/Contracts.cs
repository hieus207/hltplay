// Contracts.cs : the shared types and interfaces of the client.
// Language level: C# 5 (csc of .NET Framework 4): no string interpolation, no ?. , no => members, no nameof, no out var.
// All texts that a player can read are Vietnamese with full diacritics.
using System;
using System.Collections.Generic;

namespace HLTPlay
{
    // ======================================================================== game versions
    public enum GameKind { Unknown, HD, R2R }          // HD = AoE HD 0.5 ; R2R = classic Rise of Rome 1.0 (XArena folder AOE1R, GPlay "R2R")

    /// <summary>One exe that the driver can start.</summary>
    public sealed class GameVariant
    {
        public string ExePath;                          // full path
        public GameKind Kind;
        public string DataFile;                         // unit data file named inside the exe, e.g. data\empires.dat
        public string DataGroup;                        // "n", "a", "r" or "x:1234abcd". Two players stay in sync only when this is equal.
        public bool HasCncDdraw;                        // folder has a cnc-ddraw ddraw.dll : window mode comes from its ini
        public bool HasWndmode;                         // folder has data\wndmode.dll : window mode comes from injecting it
        public int[] Widths;                            // screen widths this exe supports, small to large
    }

    public sealed class GameInstall
    {
        public string Dir;
        public GameKind Kind;
        public List<GameVariant> Variants = new List<GameVariant>();
        public string Problem;                          // null = usable
    }

    // ======================================================================== machine check
    public enum CheckLevel { Ok, Warn, Bad }

    public sealed class CheckItem
    {
        public string Key;                              // "game", "directplay", "firewall", "registry", "lan"
        public CheckLevel Level;
        public string Title;                            // short
        public string Detail;                           // one sentence, says what to do when not Ok
        public string Action;                           // own button next to this item: "firewall-allow" = IAppVlan.AllowFirewall, "firewall-on" = IAppVlan.TurnOnFirewall; null = nothing
        public bool Fixable;                            // FixWithAdmin repairs it
    }

    public sealed class SetupReport
    {
        public GameInstall Game;
        public List<CheckItem> Items = new List<CheckItem>();
        public bool CanPlay;                            // there is a usable game; every other item is a recommendation and stops nobody
    }

    public interface ISetupService
    {
        GameInstall Inspect(string dir);                // never throws
        List<string> FindGameFolders();                 // likely folders on this PC, best first; fast (< 1 s)
        SetupReport Check(string gameDir, string saveDir);     // saveDir null = the savegame folder of the game ; no admin rights needed, < 2 s ; may be called from any thread
        string FixWithAdmin(string gameDir);            // starts this exe elevated (UAC) with "--setup <dir>", waits; null = OK, else reason. Never touches the firewall
        string AllowFirewall(string gameDir);           // only the firewall rules of our programs ("--setup <dir> --firewall-allow")
        string TurnOnFirewall(string gameDir);          // the rules, then switches the Windows firewall on ("--setup <dir> --firewall-on")
        int RunElevatedSetup(string gameDir, bool firewall);   // body of "--setup": firewall false = DirectPlay feature + CDPath, true = only the firewall rules ; returns process exit code
    }

    // ======================================================================== network adapters
    public sealed class AdapterInfo
    {
        public string Id;
        public string Name;                             // as Windows shows it
        public string Kind;                             // "Radmin VPN", "ZeroTier", "Hamachi", "Tailscale", "SoftEther", "LAN", "Wi-Fi", "Khác"
        public string Ip;
        public string Mask;
        public bool IsVirtualLan;
        public bool Recommended;                        // exactly one adapter is recommended when the list is not empty
    }

    public interface INetAdapters
    {
        List<AdapterInfo> List();                       // up, IPv4, no loopback, no 169.254.x.x
        event Action Changed;
    }

    // ======================================================================== saves
    public sealed class SavePlayer
    {
        public int Number;                              // player number inside the match (1..8)
        public string MemberId;
        public string Nickname;
        public string Civ;                              // name of the civilisation ; may be null
        public int Color, Team;                         // colour 1..8 (Ui.PlayerBrush) and side 1.. as in PlayerStats ; 0 = not known / on his own
    }

    /// <summary>Who played which number in a match. Every member keeps a copy, so anybody can reopen the match.</summary>
    public sealed class MatchRecord
    {
        public string MatchId;                          // 8 lower-case hex digits
        public string RoomName;
        public DateTime StartedUtc;
        public string DataGroup;
        public int Attempt;                             // number of the last start of this match (1 = first time, +1 each time it was continued)
        public int DroppedAtMs;                         // match clock at which somebody was lost in that attempt, 0 = nobody. Later saves of that attempt are not for everybody.
        public int DropSaveMs;                          // the extra save written at that drop (slot x) is good up to this match clock ; 0 = do not use it, the game had already taken somebody out
        public List<DropMark> Past = new List<DropMark>();      // the same two clocks of earlier attempts in which somebody was lost
        public List<SavePlayer> Players = new List<SavePlayer>();

        /// <summary>May everybody go on from this save? Not when the world in it is without the one who was lost.</summary>
        public static bool Allows(MatchRecord rec, SaveInfo s)
        {
            bool known = rec != null && rec.MatchId == s.MatchId && rec.Attempt == s.Attempt;
            int dropped = known ? rec.DroppedAtMs : 0, extra = known ? rec.DropSaveMs : 0;
            if (!known && rec != null && rec.MatchId == s.MatchId && rec.Past != null)
                foreach (DropMark d in rec.Past) if (d.Attempt == s.Attempt) { known = true; dropped = d.DroppedAtMs; extra = d.DropSaveMs; }
            if (s.AtDrop) return known && (dropped == 0 || (extra > 0 && s.WorldTimeMs <= extra));     // slot x is also "Lưu ngay" during a match
            return dropped == 0 || s.WorldTimeMs <= dropped;
        }

        /// <summary>Takes over what an older record of the same match knows about earlier attempts.</summary>
        public void CarryDrops(MatchRecord older)
        {
            if (older == null || older.MatchId != MatchId) return;
            if (Past == null) Past = new List<DropMark>();
            if (older.Past != null) foreach (DropMark d in older.Past) AddDrop(d.Attempt, d.DroppedAtMs, d.DropSaveMs);
            if (older.DroppedAtMs > 0) AddDrop(older.Attempt, older.DroppedAtMs, older.DropSaveMs);
        }

        void AddDrop(int attempt, int dropped, int extra)
        {
            if (attempt >= Attempt || Past.Exists(delegate(DropMark d) { return d.Attempt == attempt; })) return;
            Past.Add(new DropMark { Attempt = attempt, DroppedAtMs = dropped, DropSaveMs = extra });
        }
    }

    public sealed class DropMark { public int Attempt, DroppedAtMs, DropSaveMs; }

    /// <summary>How many saves are kept and offered. Everything beyond is deleted (own lan_* files only).</summary>
    public static class SaveLimits { public const int PerMatch = 3, Total = 10; }

    public sealed class SaveInfo
    {
        public string Hash;                             // sha1 hex of the file
        public string MatchId;
        public int Attempt;                             // from the file name
        public string File;                             // full path on this PC; null when the info came from another member
        public GameKind Kind;                           // version that wrote it
        public int WorldTimeMs;                         // match clock
        public DateTime WrittenUtc;
        public long Size;
        public bool AtDrop;                             // written at the moment somebody dropped
        public MatchRecord Match;                       // null when unknown
    }

    // File names: savegame\lan_<matchId>_<attempt, 2 digits><tag>_<slot>.gmx
    //   slot 0..9 = autosave rotation, x = written when somebody dropped, k = protected copy, i = received file that is about to be loaded
    //   tag = usually empty; a few lower-case letters when two clients share one game folder (tests)
    // "Newest" save of a match = highest Attempt, then highest WorldTimeMs that is not later than MatchRecord.DroppedAtMs (when that is > 0).
    public interface ISaveStore
    {
        void SetGameDir(string dir);
        void SetSaveDir(string dir);                    // null = the savegame folder of the game
        List<SaveInfo> List();                          // valid lan_* saves, newest match first, inside a match newest save first (rule above), at most SaveLimits; broken files and saves after a drop are left out
        SaveInfo Inspect(string file);                  // null when the file is broken or no save
        byte[] ReadBytes(SaveInfo save);
        SaveInfo Import(byte[] data, MatchRecord match, int attempt);   // checks, writes slot "i" of that attempt ; null when the data is no valid save
        SaveInfo Protect(SaveInfo save);                // copies it to slot "k" of its attempt, which the autosave rotation never overwrites
        void WriteMatch(MatchRecord match);
        MatchRecord ReadMatch(string matchId);          // null when unknown
        void Prune();                                   // SaveLimits: deletes own lan_* files that List() does not offer ; never one younger than 10 minutes
    }

    // ======================================================================== game driver
    public enum DisplayMode { Full, Window, Borderless }      // Full = real full screen, the default

    public enum GamePhase
    {
        None,           // no game started by this client
        Starting,       // process started, code being installed
        Menu,           // walking through the menus
        WaitingTurn,    // joiner: parked in front of the join step, waits for JoinNow()
        Joining,        // joiner: entering the session
        InLobby,        // inside the game's own lobby (session creator: the session is open)
        Loading,        // match is being generated or loaded
        Playing,        // match clock runs
        Paused,         // match clock stopped by a pause
        Finished,       // match over (score screen or back in the menu)
        Closed,         // process gone after Finished or by Close()
        Crashed,        // process gone while a match was prepared or running
        Failed          // did not get where it should; see Error. The process may still be there.
    }

    public sealed class SaveStamp
    {
        public string File;                             // file name only
        public int WorldTimeMs;
        public string Sync;                             // checksum of the world at this save: equal on every PC of a healthy match
        public bool AtDrop;
    }

    public sealed class GameStatus
    {
        public GamePhase Phase;
        public int WorldTimeMs;
        public int LobbyPlayers;                        // people in the game's lobby
        public int WorldPlayer;                         // own player number in the running match, 0 = unknown
        public int DropAtMs;                            // match clock when the game itself removed a player from the match, 0 = nobody
        public bool Straight;                           // session creator: opened without the menus of the game, the others can enter the same way
        public string Step;                             // short Vietnamese text of what is being done now
        public string Error;                            // null = fine
        public int Number;                              // lobby of a new match: own player number (= colour) while the wished one could not be chosen, 0 = all right
        public int SlowUps;                             // how often the window took longer than GameRules.SlowFrontMs to come up
        public bool Hangs;                              // in a match that is not paused the game itself takes no step: this PC makes all the others wait
        public List<SaveStamp> Saves = new List<SaveStamp>();   // saves written in this run, oldest first
    }

    public sealed class GameLaunch
    {
        public GameVariant Variant;
        public string PlayerName;                       // ASCII, 1..15 chars (see Text.ToGameName)
        public string SessionName;                      // ASCII, unique per attempt
        public bool CreatesSession;
        public string HostIp;                           // joiners: address of the session creator
        public int ExpectedNumber;                      // join order, 1 = session creator
        public int Team;                                // new match: team to be chosen in the lobby of the game (1, 2), 0 = leave it
        public int Colour;                              // new match: player number (= colour) to be chosen there, 0 = leave it
        public int TotalPlayers;
        public List<KeyValuePair<int, string>> Rows = new List<KeyValuePair<int, string>>();      // session creator, new match: row of the lobby (1..8) and PlayerName of everybody who comes
        public string LoadFile;                         // null = new match; else file name inside the folder of the saves (already checked)
        public int LoadWorldPlayer;                     // player number to take over when loading
        public int LoadWorldTimeMs;                     // match clock of the save, for the texts in the game
        public string MatchId; public int Attempt;      // for the statistics
        public MatchStats StatsBefore;                  // LoadFile: numbers of the attempt before, when known (highest values)
        public string SavePrefix;                       // "lan_<matchId>_<attempt><tag>_" ; autosave writes <SavePrefix>0.gmx .. , SaveNow writes <SavePrefix>x.gmx
        public string SaveDir;                          // folder of the saves, ASCII; null = savegame\ of the game
        public int SaveSlots;                           // 3
        public int SaveIntervalMs;                      // 30000 match time
        public int FirstSlot;
        public DisplayMode Display;
        public bool OwnDdraw;                           // with the cnc-ddraw the player let us install (IDdrawFile)
        public bool Quiet;                              // the window stays minimised until the player takes over: the lobby of the game, or the loaded match
        public int ScreenWidth;                         // 0 = driver chooses the best fit
        public string DesktopName;                      // null = normal; tests: hidden desktop
    }

    public interface IGameDriver : IDisposable
    {
        GameStatus Status { get; }                      // snapshot, never null
        event Action Changed;                           // any thread, at most ~4 times per second, always after a phase change
        void Launch(GameLaunch options);                // closes a game this driver started before; returns at once
        void JoinNow(bool straight);                    // joiner in WaitingTurn: go on and join. straight = GameStatus.Straight of the creator
        void ReadyUp();                                 // tick "I'm Ready" in the game's lobby (may be called again)
        void PressStart();                              // session creator: press Start until the match loads
        void SaveNow();                                 // save to the extra slot at once, also while the match is stuck waiting for a lost player
        void SetPaused(bool paused);
        void Close();                                   // ends the game process this driver started
        void BringToFront();
        void PrepareJoin(bool straight);                // joiner: the session is open; when it has to be found in the list, fetch that already
        void HoldAfterDrop(bool pause, bool alone, string who);     // somebody was lost: say so inside the game (who = names without diacritics); pause = this PC presses F3 for all as soon as the clock runs;
                                                        // alone = nobody else is left: without computer players the game is closed, it would only show the whole map
        void ForgetDrop();                              // the removed player had left through the menu: GameStatus.DropAtMs back to 0, the next loss counts again
        void PlayOnAfterDrop();                         // the others play on without the lost player: forget the drop, run on
        void SetPings(int[] ms);                        // the list of F4: ms from this PC to player 0..8 of the match, -1 = nothing behind the name
        void SayLag(string names);                      // whose connection holds the match up right now, as one line below the chat lines of the own screen, shown again until it changes
                                                        // (names without diacritics, null = nobody). A line about a lost player (HoldAfterDrop) goes first
    }

    // ======================================================================== room (replicated to every member)
    public enum MatchMode { New, Load }
    public enum RoomPhase { Waiting, Preparing, Playing, Interrupted }

    public sealed class MemberStatus                    // filled by the member itself
    {
        public GamePhase Game;
        public int WorldTimeMs;
        public int WorldPlayer;
        public string PlayerId;                         // player code (PlayerKey), the same for ever
        public int DropAtMs;
        public bool Straight;
        public string Step;
        public string Error;
        public GameKind Kind;                           // version of the game on that PC
        public List<string> DataGroups = new List<string>();   // groups that PC can start
        public bool SetupOk;
        public string SetupProblem;
        public List<SaveInfo> Saves = new List<SaveInfo>();    // valid saves of the room's current match on that PC (File = null)
        public string Sync;                             // "worldTimeMs:checksum" of the last autosave
        public int Number;                              // GameStatus.Number
        public string App;                              // version of this client ; null = before 0.3.3, does not choose colours
        public string Links;                            // how this PC reaches the others (LinkReport)
        public bool Hangs;                              // GameStatus.Hangs ; clients before 0.3.14 never say it
    }

    public sealed class Member
    {
        public string Id;                               // client id, constant for a PC/profile
        public string Nickname;
        public string Ip;                               // address the others use
        public int Seat;                                // 1..8, by arrival; the host can change it
        public bool Online;                             // false while the connection is lost (kept for a while so the member can come back)
        public bool Ready;                              // since 0.3.3 always set by the client itself; only hosts up to 0.3.2 look at it
        public int PingMs;                              // measured by the room host, -1 = unknown
        public int SavePlayer;                          // Mode Load: player number this member takes over, 0 = none
        public MemberStatus Status = new MemberStatus();
    }

    public sealed class ChatLine { public DateTime TimeUtc; public string From; public string Text; public bool System; }

    public sealed class MatchPlan                       // set by the room host when a start begins
    {
        public string MatchId;
        public int Attempt;                             // +1 per start; answers to an older attempt are ignored
        public MatchMode Mode;
        public List<string> Order = new List<string>(); // member ids; [0] creates the session, the others join in this order
        public List<int> Colours = new List<int>();     // Mode New: colour of each one in Order (1..8) ; empty = nobody chooses one
        public string SessionName;
        public SaveInfo Save;                           // Mode Load
        public DateTime StartedUtc;
    }

    public sealed class RoomState
    {
        public int Version;                             // +1 per change
        public string RoomId;                           // constant, also when another member takes over as host
        public string RoomName;
        public string HostId;                           // member whose client runs the room now
        public string DataGroup;                        // unit data everybody uses in this room
        public MatchMode Mode;
        public SaveInfo Save;                           // Mode Load: chosen save, null = not chosen yet
        public RoomPhase Phase;
        public string PhaseNote;                        // why it was interrupted, what is being waited for
        public MatchPlan Plan;
        public List<Member> Members = new List<Member>();   // by Seat
        public List<ChatLine> Chat = new List<ChatLine>();  // last 100
        public string Via;                              // pairs that go over a third member (Detour)
    }

    public sealed class RoomInfo                        // an entry of the room list
    {
        public string RoomId, Name, HostName, HostIp, DataGroup;
        public int Port, Players, MaxPlayers, PingMs;
        public RoomPhase Phase;
        public MatchMode Mode;
        public GameKind HostKind;
    }

    public sealed class RoomMessage { public string FromId; public string Kind; public string Body; }
    public sealed class FileMessage { public string FromId; public string FileId; public byte[] Data; }

    /// <summary>Room layer. No own server program: the client of the member who creates the room is the server for the others.</summary>
    public interface IRoomService : IDisposable
    {
        void Start(string memberId, string bindIp);     // begin looking for rooms on this adapter; call again when the adapter changes
        List<RoomInfo> Rooms { get; }                   // rooms seen in the last seconds
        event Action RoomsChanged;
        void RefreshRooms();

        void CreateRoom(string roomName, string dataGroup, Member me);  // raises RoomChanged, or Closed(reason) when it fails
        void JoinRoom(string ip, int port, Member me);  // port 0 = default; asynchronous: RoomChanged when in, Closed(reason) when refused/unreachable
        void LeaveRoom();
        RoomState Room { get; }                         // private copy of the newest state, null = in no room
        bool IsHost { get; }
        string RoomAddress { get; }                     // what others type to get into the room: address of the host, with ":port" when it is not the usual one; null = in no room
        event Action RoomChanged;
        event Action<string> Closed;                    // room is gone for this client; text says why (null = left by own wish)

        void UpdateMe(Action<Member> edit);             // change the own record; replicated to all
        void HostUpdate(Action<RoomState> edit);        // host only: change anything; atomic, replicated to all; ignored on other members. Seats may be exchanged, two on one seat are refused
        void GiveHost(string memberId);                 // host only: that member (online) runs the room from now on, this client stays in it as a member
        void SendChat(string text);
        void Kick(string memberId);                     // host only
        void Send(string toMemberId, string kind, string body);         // null = everybody including the sender; reliable, in order
        event Action<RoomMessage> Message;
        void SendFile(string toMemberId, string fileId, byte[] data);   // up to 32 MB
        event Action<FileMessage> FileReceived;
    }

    // ======================================================================== other players with the client open
    public enum PersonState { Free, InRoom, Playing, Busy, Gone }
    public sealed class Person
    {
        public string Id, Nickname, Ip, RoomName, RoomId; public PersonState State;
        public string Invite;                           // own invitation to him: null none, "sent", "got" (he sees it), "no", "busy", "lost" (did not arrive)
    }
    public sealed class RoomInvite { public string Key, FromId, FromName, RoomName, Address; public int Players; }

    /// <summary>The room service implements this too.</summary>
    /// <summary>The room search on more than the network we play on.</summary>
    public interface IRoomNets { void SetNets(List<string> others, bool search); }      // addresses of the other adapters; search = false: their rooms are not shown

    public interface IPeopleNet
    {
        void SetMe(Person me);                          // what the others see
        void SetHints(List<string> ips);                // addresses that are told directly too
        List<Person> People { get; }                    // copies
        event Action PeopleChanged;
        void Invite(string id, RoomInvite invite);
        event Action<RoomInvite> Invited;
        void AnswerInvite(string id, string key, string answer);        // yes, no, busy
        event Action<string, string> InviteAnswered;    // id, "key|answer"
    }

    public interface IAppPeople
    {
        void Invite(string id);                         // into the own room
        void AnswerInvite(string key, bool yes);        // AppState.InviteAsk
    }

    /// <summary>The language of the window.</summary>
    public interface IAppLanguage { void SetLanguage(string code); }
    public interface IAppLook { void SetPlainLook(bool plain); }      // Settings.PlainLook

    public interface IAppTray
    {
        void SetCloseQuits(bool quits);
        void TrayTold();
        void WindowHidden(bool hidden);                 // the window is only the icon next to the clock now
    }

    // ======================================================================== settings
    public sealed class Settings
    {
        public string ClientId;                         // 32 hex digits, made once
        public string Nickname;
        public string GameDir;
        public string SaveDir;                          // where the matches are saved; null = the player was not asked yet (then the savegame folder of the game)
        public string AdapterId;
        public bool NetOnly;                            // rooms of AdapterId only; false = of every network of this PC
        public DisplayMode Display;
        public string LastRoomIp;                       // to offer "back to the room"
        public int LastRoomPort;
        public string LastRoomId;
        public string LastMatchId;
        public string GroupCode;                        // virtual LAN group (ContractsVlan.cs); null = none
        public bool AddrAsked;                          // the same once more for the service of 0.3.6, which makes entering a group quick
        public string Language;                         // "vi", "en" ... as the files in src\lang; null = not decided yet (first start)
        public bool CloseQuits, TrayTold;               // the X of the window ends the program (else it hides next to the clock); the player was told once where it went
        public string HelpSaid;                         // which help was offered already (GameHelp), "borderless,cnc"
        public int SlowUps;                             // how often the game came up slowly since the last offer
        public bool UseDdraw;                           // the player let us install cnc-ddraw
        public bool AutoCarry;                          // two others with a weak way may go over this PC without asking the player each time
        public int Ip6Mode;                             // IPv6 of the home card: 0 not chosen yet (asked when it could help), 1 on and stays on, 2 on only while the program runs, 3 never
        public bool Ip6Ours;                            // it was off and we switched it on: only then it is ever switched off again
        public string Ip6None;                          // "router|yyyy-MM-dd": this router handed out no IPv6 on that day, not tried again for a week
        public bool PlainLook;                          // no snow and lights around Christmas (ui/Festive.cs)
        public bool PathAsked;                          // Windows was asked once for the path service (IPathService); never again by itself
    }

    public interface ISettingsStore
    {
        string ProfileDir { get; }                      // %APPDATA%\DeCheLAN or --profile
        Settings Load();                                // never throws, fills defaults
        void Save(Settings settings);
    }

    // ======================================================================== what the window shows and can do
    public enum Page { Setup, Home, Room }

    public sealed class AppState                        // immutable snapshot for the window
    {
        public Page Page;
        public Settings Settings;
        public SetupReport Setup;                       // null = still checking
        public bool SetupBusy;
        public List<string> GameFolders = new List<string>();   // suggestions
        public List<AdapterInfo> Adapters = new List<AdapterInfo>();
        public string AdapterId;                        // the network our own room is made on (and the only one that is searched while AllNets is false)
        public bool AllNets;
        public string MyIp;
        public string SaveDir;                          // folder of the saves: the chosen one, or our suggestion while Settings.SaveDir is null
        public UpdateState Update;                      // newer version of the client (ContractsUpdate.cs); null = none known
        public VlanState Vlan;                          // virtual LAN that comes with the client (ContractsVlan.cs); null = not available
        public List<RoomInfo> Rooms = new List<RoomInfo>();
        public bool RoomsBusy;
        public string Busy;                             // "Đang vào phòng…" ; null = nothing blocks
        public SaveInfo Resume;                         // interrupted match that can be continued, for the home page; null = none
        public List<SaveInfo> Saves = new List<SaveInfo>();
        public RoomState Room;                          // null when in no room
        public string RoomAddress;                      // to pass on to friends, see IRoomService.RoomAddress
        public string MyId;
        public bool IsHost;
        public GameStatus Game;                         // own game
        public string LinkWarn;                         // a pair of players reaches each other badly; null = fine
        public bool PathOld;                            // with PathMissing: it is there, but from an older client
        public bool PathMissing, PathBusy;              // PathMissing: the group network is there, the path service is not (a button on the setup page)
        public List<Person> People = new List<Person>();        // everybody else with the client open in this network
        public List<string> Quiet = new List<string>();         // PCs of the group network that are on, but not in HLTPlay: last name, "" = unknown (PeerNames)
        public RoomInvite InviteAsk;                    // somebody invites; null = nobody
        public HelpAsk HelpAsk;                         // an offer because the game does not open or is slow (IAppHelp); null = none
        public List<NetEvent> NetLog = new List<NetEvent>();     // the diary of the network map, oldest first
        public string Ip6Ask;                           // the question about IPv6 is due: names of those this PC has no direct way to; null = no question
        public string Ip6Note;                          // one line for the settings page about IPv6 here; null = nothing to say
        public bool Ip6Fixed;                           // the card has IPv6 on by itself: nothing to choose
        public DetourAsk DetourAsk;                     // a question about a detour (LinkRules.AskFor); null = none
        public bool CanStart;                           // host: the start button works
        public string StartHint;                        // why it does not work yet / what will happen
        public bool CanResume;                          // host, after an interruption: a save to continue from exists
        public SaveInfo ResumeSave;
        public MatchStats Stats;                        // last match that is over, null = none (or one is running). ContractsStats.cs
        public SiteState Site;
        public int StatsShow;                           // +1 when a match has just ended: open the statistics
    }

    public interface IApp
    {
        AppState State { get; }
        event Action Changed;                           // any thread
        event Action<string, CheckLevel> Notice;        // short message to show for a few seconds; any thread

        void SetNickname(string name);
        void SetGameDir(string dir);
        void SetSaveDir(string dir);
        void SetAdapter(string adapterId);              // "*" = every network
        void SetDisplay(DisplayMode mode);
        void RecheckSetup();
        void FixSetup();                                // asks for admin rights
        void GoHome();                                  // Setup -> Home, when a nickname and a usable game folder are set
        void OpenSetup();

        void RefreshRooms();
        void CreateRoom(string name);
        void JoinRoom(RoomInfo room);
        void JoinByIp(string ip);
        void OpenRoomForResume();                       // home page: create a room that is already set to continue State.Resume
        void LeaveRoom();

        void SendChat(string text);
        void SetMode(MatchMode mode);                   // host
        void ChooseSave(string saveHash);               // host
        void SetDataGroup(string group);                // host
        void AssignSavePlayer(string memberId, int number);     // host; swaps when somebody else has that number
        void Kick(string memberId);                     // host
        void MoveMember(string memberId, int seat);     // host, waiting room: changes places with whoever sits there (odd seats = team 1, even = team 2). Who gets to seat 1 runs the room
        void StartMatch();                              // host
        void AbortStart();                              // host: stop a start that hangs
        void ResumeAfterDrop();                         // host: continue from State.ResumeSave
        void PlayOnAfterDrop();                         // host, after an interruption: the others play on without the lost player
        void SaveNow();
        void SetPaused(bool paused);
        void ShowGame();
        void CloseGame();
    }

    /// <summary>A question in the window about one pair: to the one in the middle, or to the room host who should be in the middle.</summary>
    public sealed class DetourAsk
    {
        public string Key, Title, Text; public bool Pick;
        public string Stay;                             // Pick: the button that leaves it to ZeroTier, with the ping
        public List<DetourChoice> Choices = new List<DetourChoice>();
    }
    public sealed class DetourChoice { public string Id, Name; public int Ms; public bool Auto; }          // Auto = says yes by itself
}
