// ContractsVlan.cs : the virtual LAN that comes with the client, so that nobody has to install or configure one by hand.
using System;
using System.Collections.Generic;

namespace DeCheLan
{
    public enum VlanPhase
    {
        Unknown,        // not looked yet
        NotInstalled,   // the virtual LAN program is not on this PC, or it is too old for us
        Installing,     // our elevated step is running
        ServiceDown,    // installed, but its service does not answer
        NoGroup,        // works, but no group code is set
        Connecting,     // joined the group, waits for an address
        Ready,          // Ip is valid
        Failed          // see Error
    }

    public enum VlanStep { None, Leave, Card, Windows, Announce }       // of Connecting: leaving the old group, making the network card, Windows writes its firewall rules, telling the others the address

    public sealed class VlanPeer                        // another PC of the group that was seen
    {
        public string Ip;                               // may be null when only the node is known
        public int LatencyMs;                           // -1 = unknown
        public bool Direct;                             // false = the traffic goes through a relay, which is slower
    }

    public sealed class VlanState                       // immutable snapshot
    {
        public VlanPhase Phase;
        public string GroupCode;                        // as shown to the players; null = none
        public string Ip;                               // own address in the group; null until Ready
        public string AdapterName;
        public string Product;                          // name and version of the program, for the log and the setup page
        public string Net;                              // signs of this network that keep a direct way from being found (LinkReport.Net); null = not looked yet
        public bool FirewallOff;                        // Windows has no firewall on: only a recommendation (IAppVlan.TurnOnFirewall), the group works without it
        public string Error;                            // Vietnamese: what happened and what to do; null = fine
        public List<VlanPeer> Peers = new List<VlanPeer>();
        public VlanStep Step;                           // only while Connecting
        public bool Leaves;                             // this connecting began in another group, so there is a step Leave
        public DateTime SinceUtc;                       // when this connecting began
        public int UsualMs;                             // how long the same took on this PC the last time; 0 = not known
    }

    public interface IVirtualLan : IDisposable
    {
        VlanState State { get; }                        // never null
        event Action Changed;                           // any thread
        void Refresh();                                 // look again; returns at once
        void Connect(string groupCode);                 // join the group and leave the group we joined before; returns at once
        void Tidy();                                    // a good moment to really leave groups that were only silenced; returns at once
        void Disconnect();                              // leave our group; returns when done, at the latest after 3 s
        string NewGroupCode();                          // random, cannot be guessed
        string NormalizeCode(string text);              // tolerant about case, blanks and dashes; null = no valid code
        string InstallWithAdmin();                      // starts this exe elevated with "--vlan-setup", waits; null = OK, else reason
        string RemoveWithAdmin();                       // starts this exe elevated with "--vlan-remove", waits; null = OK, else reason
        int RunElevatedInstall();                       // body of "--vlan-setup"; 0 = OK or nothing to do
        int RunElevatedRemove();                        // body of "--vlan-remove": takes away what RunElevatedInstall added
    }

    /// <summary>AppController implements this next to IApp; the window casts.</summary>
    public interface IAppVlan
    {
        void InstallVlan();                             // asks for admin rights
        void NewGroup();                                // makes a new code and connects
        void SetGroupCode(string code);                 // connects; a wrong code gives a Notice
        void ReconnectVlan();
        void RemoveVlan();                              // asks for admin rights; takes away what InstallVlan added
        void AllowFirewall();                           // asks for admin rights; only allows our programs, the firewall itself stays as it is
        void TurnOnFirewall();                          // asks for admin rights; Windows firewall on, with our programs allowed
    }
}
