// RoomOptions.cs : ports and time limits of the room layer. The defaults are what the real client uses;
// tests pass shorter times and other ports.
using System;
using System.Collections.Generic;

namespace DeCheLan
{
    public sealed class RoomOptions
    {
        public const int DefaultRoomPort = 47800;
        public const int DefaultDiscoveryPort = 47801;

        public string Name;                             // tag in the log, for several clients in one log file
        public int RoomPort = DefaultRoomPort;          // TCP port this client listens on while it is in a room (0 = any free port)
        public int DiscoveryPort = DefaultDiscoveryPort;// UDP port for the room search
        public string MulticastGroup = "239.255.71.80"; // room search also goes to this group (ZeroTier drops broadcast); null = broadcast only
        public int MaxPlayers = 8;

        public int TickMs = 200;                        // housekeeping interval
        public int HeartbeatMs = 2000;                  // a ping in each direction
        public int PeerTimeoutMs = 6000;                // nothing received for this long : the connection counts as lost
        public int ConnectTimeoutMs = 4000;             // JoinRoom
        public int HandshakeTimeoutMs = 5000;           // answer to the first message
        public int ProbeTimeoutMs = 1200;               // short connects while looking for the new host
        public int SendTimeoutMs = 10000;               // a send that is stuck this long ends the connection

        public int HostGraceMs = 4000;                  // the host does not answer : try the same host again for this long before anybody takes over
        public int ElectPatienceMs = 8000;              // a member with a lower seat that is alive but does not take over within this time is skipped
        public int TakeoverLimitMs = 25000;             // no room found after this : Closed
        public int RivalProbeMs = 3000;                 // host: first look for a second host of the same room after this, then more rarely
        public int TakeoverWaitMs = 10000;              // new host: members that have not arrived after this are shown as offline
        public bool OnlyBoundAdapter = true;            // answer only on the address given to Start (and on 127.0.0.1)
        public int OfflineKeepMs = 30000;               // phase Waiting: an offline member is removed after this
        public int ElectingRetryMs = 10000;             // JoinRoom: the room is changing its host, keep trying this long

        public int AnnounceMs = 2000;                   // host: broadcast of the room entry
        public int QueryMs = 2000;                      // searcher: question into the network
        public int RoomTtlMs = 6000;                    // a room entry that was not seen for this long disappears

        public int MaxFileBytes = 32 * 1024 * 1024;
        public int FileChunkBytes = 16 * 1024;
        public int BulkBytesPerSecond = 0;              // 0 = no limit; else files are sent at most this fast per connection
        public long MaxBulkQueueBytes = 40L * 1024 * 1024;  // host: file data waiting for one slow member; more than this ends that transfer
        public int FileIdleMs = 60000;                  // a file that got no data for this long is dropped

        public bool SystemChat = true;                  // room host writes "… đã vào phòng" lines into the chat
        public List<string> ProbeAddresses = new List<string>();    // "ip" or "ip:port": asked directly in addition to the broadcast (Tailscale)
        public string KnownFile;                        // the addresses of everybody ever met, asked directly too: the group network of ZeroTier carries no broadcast. null = not kept

        public int ProtocolVersion = 0;                 // tests only: 0 = the real version
        public int MinProtocolVersion = 0;              // tests only

        public RoomOptions Clone()
        {
            RoomOptions o = (RoomOptions)MemberwiseClone();
            o.ProbeAddresses = new List<string>(ProbeAddresses ?? new List<string>());
            return o;
        }
    }
}
