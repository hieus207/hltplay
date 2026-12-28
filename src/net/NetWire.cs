// NetWire.cs : what travels between two clients.
//
// TCP: frames of  DC 4C <type> 00 <length, 4 bytes little endian> <payload>.  Payload is JSON (UTF-8) except for Ping, Pong and FileChunk.
// The first frame of a connection is Hello or Claim; its JSON has "app" and "proto", and that must stay so in every later version,
// because it is how an old and a new client tell each other apart.
// UDP (room search): the 4 bytes "DCL1" followed by JSON (WDisc).
using System;
using System.Collections.Generic;
using System.Text;

namespace DeCheLan.Net
{
    internal static class Wire
    {
        public const string App = "DeCheLAN";
        public const int Proto = 1;             // version of this protocol
        public const int MinProto = 1;          // oldest version this client still talks to

        public const byte M0 = 0xDC, M1 = 0x4C;
        public const int HeaderBytes = 8;

        public const byte Hello = 1, Welcome = 2, Refuse = 3, Delta = 4, Full = 5, Me = 6, Chat = 7, Msg = 8, Bye = 9, Resync = 10,
                          Ping = 11, Pong = 12, FileBegin = 13, FileChunk = 14, FileEnd = 15, FileAbort = 16, FileNak = 17,
                          Claim = 18, ClaimReply = 19;

        public const int MaxPreAuthFrame = 512 * 1024;      // Hello carries one member record
        public const int MaxCtlFrame = 8 * 1024 * 1024;
        public const int MaxChunkPayload = 256 * 1024 + 8;
        public const int MaxKind = 64;
        public const int MaxBody = 256 * 1024;
        public const int MaxFileId = 200;
        public const int MaxChat = 500;

        public static readonly byte[] UdpMagic = new byte[] { (byte)'D', (byte)'C', (byte)'L', (byte)'1' };
        public const int MaxDatagram = 4096;

        public static byte[] Frame(byte type, byte[] payload, int offset, int count)
        {
            byte[] f = new byte[HeaderBytes + count];
            f[0] = M0; f[1] = M1; f[2] = type; f[3] = 0;
            f[4] = (byte)count; f[5] = (byte)(count >> 8); f[6] = (byte)(count >> 16); f[7] = (byte)(count >> 24);
            if (count > 0) Buffer.BlockCopy(payload, offset, f, HeaderBytes, count);
            return f;
        }

        public static byte[] Frame(byte type, byte[] payload) { return Frame(type, payload, 0, payload == null ? 0 : payload.Length); }

        public static byte[] Json(byte type, object dto) { return Frame(type, NetJson.Bytes(dto)); }

        public static byte[] Time(byte type, long ms) { return Frame(type, BitConverter.GetBytes(ms)); }

        /// <summary>FileChunk: transfer number, offset, data.</summary>
        public static byte[] Chunk(int xid, int offset, byte[] data, int from, int count)
        {
            byte[] f = new byte[HeaderBytes + 8 + count];
            int len = 8 + count;
            f[0] = M0; f[1] = M1; f[2] = FileChunk; f[3] = 0;
            f[4] = (byte)len; f[5] = (byte)(len >> 8); f[6] = (byte)(len >> 16); f[7] = (byte)(len >> 24);
            PutInt(f, 8, xid);
            PutInt(f, 12, offset);
            Buffer.BlockCopy(data, from, f, 16, count);
            return f;
        }

        public static void PutInt(byte[] b, int at, int v)
        {
            b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); b[at + 2] = (byte)(v >> 16); b[at + 3] = (byte)(v >> 24);
        }

        public static int GetInt(byte[] b, int at)
        {
            return b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24);
        }

        public static byte[] Datagram(WDisc d)
        {
            byte[] j = NetJson.Bytes(d);
            byte[] r = new byte[4 + j.Length];
            Buffer.BlockCopy(UdpMagic, 0, r, 0, 4);
            Buffer.BlockCopy(j, 0, r, 4, j.Length);
            return r;
        }
    }

    // --------------------------------------------------------------------------- messages (public fields, read and written as JSON)
    internal sealed class WHello
    {
        public string app;
        public int proto;                       // version of the sender
        public int min;                         // oldest version the sender accepts
        public string id;                       // member id
        public Member me;                       // own record (nickname, ready, status)
        public string roomId;                   // null = whatever room is open there; else the room the sender belongs to
        public int term;                        // host generation the sender knows of that room
        public int port;                        // TCP port the sender listens on (to take over, to redirect)
    }

    internal sealed class WPort { public string id; public int port; }

    internal sealed class WWelcome
    {
        public int proto;
        public int term;
        public RoomState state;
        public List<WPort> ports = new List<WPort>();
        public int ack;                         // number of the last Me message of the receiver that is inside state
    }

    internal sealed class WRefuse
    {
        public string code;                     // old, hostold, full, badid, sameid, busy, noroom, otherroom, electing, stale, redirect
        public string text;
        public string ip;                       // redirect: where the room is
        public int port;
        public int proto;
    }

    internal sealed class WMem
    {
        public string id;
        public Member a;                        // the record without Status.Saves; null = unchanged
        public bool hs;                         // s is set
        public List<SaveInfo> s = new List<SaveInfo>();
        public int port;
        public int ack;
    }

    internal sealed class WDelta
    {
        public int b;                           // version this change builds on
        public int v;                           // version after it
        public int term;
        public RoomState head;                  // everything except Members and Chat; null = unchanged
        public List<WMem> mem = new List<WMem>();
        public List<string> del = new List<string>();
        public int chatDrop;                    // lines removed from the top
        public List<ChatLine> chatAdd = new List<ChatLine>();
    }

    internal sealed class WMe
    {
        public int n;                           // counter of the sender
        public string nick;                     // null = unchanged
        public int ready = -1;                  // -1 = unchanged
        public MemberStatus st;                 // without Saves; null = unchanged
        public bool hsaves;
        public List<SaveInfo> saves = new List<SaveInfo>();
    }

    internal sealed class WChat { public string text; }

    internal sealed class WMsg
    {
        public string to;
        public bool all;
        public string from;
        public string kind;
        public string body;
    }

    internal sealed class WBye
    {
        public string code;                     // leave, kick, replaced, moved, hostleft, handover
        public string ip;                       // moved: the room is now there
        public int port;
        public string next;                     // hostleft, handover: member that takes over
    }

    internal sealed class WFileBegin
    {
        public int x;                           // transfer number on this connection
        public string to;
        public bool all;
        public string from;
        public string fid;
        public int size;
        public string sha;
    }

    internal sealed class WFileEnd { public int x; }

    internal sealed class WFileNak
    {
        public string to;                       // member who sent the file
        public string by;                       // member who did not get it
        public string fid;
        public string why;
    }

    internal sealed class WClaim
    {
        public string app;
        public int proto;
        public string roomId;
        public string hostId;
        public int term;
        public int seat;                        // seat of the claiming host
        public int n;                           // members connected to it
        public int port;                        // its room port
    }

    internal sealed class WClaimReply
    {
        public string r;                        // yield, mine, member, electing, none
        public int term;
        public int seat;
        public int n;
        public string ip;
        public int port;
    }

    internal sealed class WDisc
    {
        public string t;                        // q = question, r = answer, a = announcement, g = room is gone
        public int proto;
        public long n;                          // clock of the asker, echoed in the answer
        public string roomId;
        public RoomInfo room;
        public int term;
        public int seat;
        public int n2;                          // members connected to the host
        public string know;                     // p: addresses of others who are there now, "ip,ip": who meets one of the group finds all
        public WPerson who;                     // p, i, j: see NetPeople.cs
    }
}
