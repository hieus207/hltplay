// LinkProbe.cs : asks every other member twice a second over UDP and keeps the last answers. Both sides ask from and to the same port,
// so the Windows firewall sees the answers as wanted even where our program has no rule yet. 24 bytes per question: nothing for any line.
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace DeCheLan.Net
{
    internal sealed class LinkProbe : ILinkProbe
    {
        const int DefaultPort = 47803, EveryMs = 500, LateMs = 2000, Keep = 24, Least = 8;
        sealed class Sent { public int Seq; public long At; public int Ms = -1; }
        sealed class Peer { public string Id, Key; public IPEndPoint Ep; public bool Seen; public readonly List<Sent> Log = new List<Sent>(); }

        readonly object _l = new object();
        readonly NetLog _log; readonly int _token = Guid.NewGuid().GetHashCode();
        readonly Dictionary<string, Peer> _peers = new Dictionary<string, Peer>();
        Socket _s; string _me, _ip; int _seq; volatile bool _end; Thread _send;

        public LinkProbe(string logFile) { _log = new NetLog(logFile, "links"); }
        public int Port { get; private set; }

        public void Start(string myId, string bindIp)
        {
            lock (_l)
            {
                if (_end || string.IsNullOrEmpty(myId) || myId.Length != 8 || (_s != null && _ip == bindIp && _me == myId)) return;
                Shut(); _me = myId; _ip = bindIp;
                IPAddress ip; if (!IPAddress.TryParse(bindIp ?? "", out ip)) return;
                for (int i = 0; i < 2 && _s == null; i++)
                {
                    Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                    try { s.ExclusiveAddressUse = true; s.Bind(new IPEndPoint(ip, i == 0 ? DefaultPort : 0)); _s = s; }
                    catch (SocketException e) { NetUtil.CloseQuietly(s); if (i == 1) _log.Write("Đo mạng: không mở được cổng (" + e.SocketErrorCode + ")."); }
                }
                if (_s == null) return;
                try { _s.IOControl(unchecked((int)0x9800000C), new byte[] { 0, 0, 0, 0 }, null); } catch (Exception) { }      // no error for a peer that is not there
                Port = ((IPEndPoint)_s.LocalEndPoint).Port;
                Socket mine = _s; NetUtil.StartThread("links-read", delegate { Read(mine); });
                if (_send == null) _send = NetUtil.StartThread("links-ask", Ask);
            }
        }

        void Shut() { NetUtil.CloseQuietly(_s); _s = null; Port = 0; _peers.Clear(); }
        public void Stop() { lock (_l) { Shut(); _ip = null; } }
        public void Dispose() { lock (_l) { _end = true; Shut(); } }

        public void SetPeers(List<LinkPeer> peers)
        {
            lock (_l)
            {
                List<string> gone = new List<string>(_peers.Keys);
                foreach (LinkPeer p in peers)
                {
                    IPAddress ip;
                    if (p.Id == null || p.Id.Length != 8 || p.Id == _me || p.Port < 1 || p.Port > 65535 || !IPAddress.TryParse(p.Ip ?? "", out ip)) continue;
                    gone.Remove(p.Id); string key = p.Ip + ":" + p.Port; Peer have;
                    if (!_peers.TryGetValue(p.Id, out have) || have.Key != key) _peers[p.Id] = new Peer { Id = p.Id, Key = key, Ep = new IPEndPoint(ip, p.Port) };
                }
                foreach (string id in gone) _peers.Remove(id);
            }
        }

        public List<LinkResult> Results()
        {
            List<LinkResult> r = new List<LinkResult>(); long now = NetUtil.Ms;
            lock (_l)
                foreach (Peer p in _peers.Values)
                {
                    List<int> ms = new List<int>(); int all = 0;
                    foreach (Sent s in p.Log) if (s.Ms >= 0) { all++; ms.Add(s.Ms); } else if (now - s.At > LateMs) all++;
                    if (all < Least) continue;
                    ms.Sort(); r.Add(new LinkResult { Id = p.Id, Ms = ms.Count == 0 ? -1 : ms[ms.Count / 2], Loss = (all - ms.Count) * 100 / all });
                }
            return r;
        }

        static byte[] Pack(byte kind, int token, int seq, string from, string to)
        {
            byte[] b = new byte[32]; Encoding.ASCII.GetBytes("DCL").CopyTo(b, 0); b[3] = kind;
            BitConverter.GetBytes(token).CopyTo(b, 4); BitConverter.GetBytes(seq).CopyTo(b, 8);
            Encoding.ASCII.GetBytes(from).CopyTo(b, 16); Encoding.ASCII.GetBytes(to).CopyTo(b, 24); return b;
        }

        void Ask()
        {
            while (!_end)
            {
                Thread.Sleep(EveryMs);
                lock (_l)
                {
                    if (_s == null) continue;
                    foreach (Peer p in _peers.Values)
                    {
                        Sent s = new Sent { Seq = ++_seq, At = NetUtil.Ms }; p.Log.Add(s); if (p.Log.Count > Keep) p.Log.RemoveAt(0);
                        try { _s.SendTo(Pack(1, _token, s.Seq, _me, p.Id), p.Ep); } catch (Exception) { }
                    }
                }
            }
        }

        void Read(Socket s)
        {
            byte[] b = new byte[64];
            while (!_end)
            {
                int n; EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                try { n = s.ReceiveFrom(b, ref from); }
                catch (ObjectDisposedException) { return; }
                catch (SocketException) { lock (_l) if (_s != s) return; Thread.Sleep(20); continue; }
                long now = NetUtil.Ms;
                if (n != 32 || b[0] != 'D' || b[1] != 'C' || b[2] != 'L') continue;
                string a = Encoding.ASCII.GetString(b, 16, 8), c = Encoding.ASCII.GetString(b, 24, 8); int seq = BitConverter.ToInt32(b, 8), token = BitConverter.ToInt32(b, 4);
                lock (_l)
                {
                    if (_s != s) return;
                    Peer p;
                    if (b[3] == 1 && c == _me && _peers.ContainsKey(a)) { try { s.SendTo(Pack(2, token, seq, _me, a), from); } catch (Exception) { } }       // only members of the room get an answer
                    else if (b[3] == 2 && c == _me && token == _token && _peers.TryGetValue(a, out p))
                    {
                        if (!p.Seen) { p.Seen = true; p.Log.RemoveAll(delegate(Sent x) { return x.Seq < seq; }); }      // before the first answer he did not know us yet: nothing was lost
                        foreach (Sent x in p.Log) if (x.Seq == seq && x.Ms < 0) x.Ms = (int)Math.Min(60000, now - x.At);
                    }
                }
            }
        }
    }
}
