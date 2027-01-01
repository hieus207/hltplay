// ContractsLinks.cs : how well every pair of players in the room reaches each other, and the detour over a third player.
// The game talks from every PC to every other PC, so a bad pair hurts all, also when both reach the host well.
using System;
using System.Collections.Generic;

namespace HLTPlay
{
    public sealed class LinkPeer { public string Id, Ip; public int Port; }            // Id = first 8 characters of the member id
    public sealed class LinkResult { public string Id; public int Ms = -1, Loss; }     // Ms -1 = no answer at all; Loss in percent

    /// <summary>Small UDP questions to every other member, twice a second.</summary>
    public interface ILinkProbe : IDisposable
    {
        int Port { get; }                               // 0 = not running
        void Start(string myId, string bindIp);
        void Stop();
        void SetPeers(List<LinkPeer> peers);
        List<LinkResult> Results();                     // only peers that were asked often enough
    }

    /// <summary>Changes the way inside the group network (and nowhere else). A small Windows service does it, installed once with admin rights.</summary>
    public interface IPathService : IDisposable
    {
        bool Installed { get; }
        bool Old { get; }                               // installed by an older client: it cannot give the group's card its address, so entering a group is slow
        bool Fits(string ip);                           // an address of the group network
        string InstallWithAdmin();                      // waits; null = OK, else reason
        /// <summary>The whole wanted state: destination -> next hop, and whether this PC passes traffic on. Returns at once; Now tells what is really set.</summary>
        void Want(Dictionary<string, string> routes, bool forward);
        bool Forwarding { get; }                        // really on
        Ip6State Ip6Look();                             // IPv6 of the home card as Windows shows it; needs no rights
        bool Ip6Ready { get; }                          // the installed service knows the order for IPv6 (since 0.3.18)
        string Ip6(bool on);                            // waits, some seconds: has the service set or take back the tick. null = done, else the reason. Off only undoes what we switched on
    }

    /// <summary>What Windows shows about IPv6 on the card that leads to the router. Card == null: no usual home network here.</summary>
    public sealed class Ip6State
    {
        public string Card, CardId, Gate;               // name as Windows shows it ("Ethernet"), id = {GUID}, IPv4 address of the router
        public bool Bound;                              // the tick "Internet Protocol Version 6" of this card
        public bool Local, Global, Gateway;             // fe80 address / address of the Internet / a router for IPv6
        public bool Policy;                             // switched off for the whole PC in the registry: the tick alone does not help, a restart is needed
        public override string ToString() { return Card == null ? "no home card" : Card + " bound=" + Bound + " local=" + Local + " global=" + Global + " gateway=" + Gateway + " policy=" + Policy; }
    }

    /// <summary>One line in the diary of the network map (core/LinkDiary.cs).</summary>
    public sealed class NetEvent { public DateTime TimeUtc; public string Pair, Text, Why; public int Level; }     // Level as LinkRules.Level; Why may be null

    public interface IAppLinks
    {
        void SetAutoCarry(bool on);                     // Settings.AutoCarry; off also ends the help that runs now
        void SetIp6(int mode);                          // Settings.Ip6Mode 1..3, from the question or the settings page; 0 = not now, asked again at the next start
        void InstallPath();                             // asks for admin rights, once per PC
        void AnswerDetour(string key, bool yes);        // AppState.DetourAsk, the one in the middle
        void PickDetour(string key, string memberOrNull);   // AppState.DetourAsk.Pick, the room host; null = ZeroTier
        void SetDetour(string a, string b, string memberOrNull);    // the room host, any pair, from the network map: who is asked for it; null = leave the pair as it is. Short ids
    }
}
