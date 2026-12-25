// NetPeer.cs : one TCP connection. A reader thread and a writer thread; two send lanes: small messages always go before file data,
// so a ping or a chat line waits for at most one file chunk. Nothing here blocks the caller.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace DeCheLan.Net
{
    /// <summary>Something for the slow lane that produces its frames one by one.</summary>
    internal interface INetBulk
    {
        int Xid { get; }
        long HeldBytes { get; }                 // memory this entry keeps busy (0 when it only points into the caller's array)
        byte[] Next();                          // next frame; null when there is nothing more
        bool Done { get; }
    }

    internal sealed class NetBulkFrame : INetBulk
    {
        readonly byte[] _frame;
        readonly int _xid;
        bool _done;
        public NetBulkFrame(int xid, byte[] frame) { _xid = xid; _frame = frame; }
        public int Xid { get { return _xid; } }
        public long HeldBytes { get { return _frame.Length; } }
        public byte[] Next() { if (_done) return null; _done = true; return _frame; }
        public bool Done { get { return _done; } }
    }

    /// <summary>A whole file of this client: Begin, the chunks cut on the fly, End.</summary>
    internal sealed class NetBulkFile : INetBulk
    {
        readonly int _xid;
        readonly byte[] _begin;
        readonly byte[] _data;
        readonly int _chunk;
        int _state;                             // 0 begin, 1 chunks, 2 end, 3 done
        int _offset;

        public NetBulkFile(int xid, WFileBegin begin, byte[] data, int chunk)
        {
            _xid = xid;
            _begin = Wire.Json(Wire.FileBegin, begin);
            _data = data;
            _chunk = Math.Max(1024, Math.Min(chunk, Wire.MaxChunkPayload - 8));
        }

        public int Xid { get { return _xid; } }
        public long HeldBytes { get { return 0; } }
        public bool Done { get { return _state == 3; } }

        public byte[] Next()
        {
            if (_state == 0) { _state = _data.Length == 0 ? 2 : 1; return _begin; }
            if (_state == 1)
            {
                int n = Math.Min(_chunk, _data.Length - _offset);
                byte[] f = Wire.Chunk(_xid, _offset, _data, _offset, n);
                _offset += n;
                if (_offset >= _data.Length) _state = 2;
                return f;
            }
            if (_state == 2)
            {
                _state = 3;
                WFileEnd e = new WFileEnd(); e.x = _xid;
                return Wire.Json(Wire.FileEnd, e);
            }
            return null;
        }
    }

    /// <summary>A file that is arriving.</summary>
    internal sealed class NetInFile
    {
        public int Xid;
        public string From;
        public string FileId;
        public string Sha;
        public byte[] Buffer;
        public int Got;
        public long LastMs;
    }

    /// <summary>Host: a file of one member that is passed on to others while it arrives.</summary>
    internal sealed class NetRelay
    {
        public sealed class Leg { public NetPeer Dest; public int Xid; public string MemberId; }
        public string FileId;
        public int Size;
        public int Got;
        public long LastMs;
        public List<Leg> Legs = new List<Leg>();
        public NetInFile Local;                 // the host itself is a receiver
    }

    internal sealed class NetPeer
    {
        struct CtlItem { public byte[] Frame; public bool Final; }

        public const long MaxCtlBytes = 16L * 1024 * 1024;
        public const int MaxCtlFrames = 20000;

        public readonly Socket Sock;
        public readonly string RemoteIp;
        public readonly int RemotePort;
        public readonly string LocalIp;
        public readonly bool Inbound;
        public readonly long CreatedMs = NetUtil.Ms;

        // set by the service (under its lock)
        public volatile bool Authed;
        public string MemberId;
        public bool IsLink;                     // member side: the connection to the room host
        public string ByeCode;                  // a goodbye was received or sent on it
        public long LastPingSentMs;
        public long ClosingSinceMs;             // a last frame was queued; the socket is closed after it
        public readonly Dictionary<int, NetInFile> In = new Dictionary<int, NetInFile>();
        public readonly Dictionary<int, NetRelay> Relay = new Dictionary<int, NetRelay>();

        // set by the reader thread
        long _lastRecv = NetUtil.Ms;
        public long LastRecvMs { get { return Interlocked.Read(ref _lastRecv); } set { Interlocked.Exchange(ref _lastRecv, value); } }
        volatile int _rttMs = -1;
        readonly int[] _rttRing = new int[] { -1, -1, -1, -1 };
        int _rttAt;

        readonly object _q = new object();
        readonly Queue<CtlItem> _ctl = new Queue<CtlItem>();
        readonly LinkedList<INetBulk> _bulk = new LinkedList<INetBulk>();
        readonly AutoResetEvent _wake = new AutoResetEvent(false);
        long _ctlBytes;
        long _bulkHeld;
        double _bulkNextMs;
        readonly int _bulkRate;
        readonly Func<bool> _frozen;
        volatile bool _closed;
        volatile string _closeReason;
        bool _started;
        Action<NetPeer, byte, byte[]> _onFrame;
        Action<NetPeer, string> _onClosed;

        public NetPeer(Socket sock, bool inbound, RoomOptions o, Func<bool> frozen)
        {
            Sock = sock;
            Inbound = inbound;
            _bulkRate = o.BulkBytesPerSecond;
            _frozen = frozen;
            string rip = "?", lip = "?"; int rport = 0;
            try { IPEndPoint r = (IPEndPoint)sock.RemoteEndPoint; rip = r.Address.ToString(); rport = r.Port; } catch (Exception) { }
            try { lip = ((IPEndPoint)sock.LocalEndPoint).Address.ToString(); } catch (Exception) { }
            RemoteIp = rip; RemotePort = rport; LocalIp = lip;
            try
            {
                sock.NoDelay = true;
                sock.SendBufferSize = 32 * 1024;        // little data ahead of a small message inside Windows
                sock.SendTimeout = o.SendTimeoutMs;
                sock.ReceiveTimeout = 0;                // the service watches the clock and closes the socket
            }
            catch (Exception) { }
        }

        public bool Closed { get { return _closed; } }
        public string Where { get { return RemoteIp + ":" + RemotePort; } }
        public int RttMs { get { return _rttMs; } }

        /// <summary>The handlers run on the reader thread. onClosed is called exactly once, always from the reader thread.</summary>
        public void Start(Action<NetPeer, byte, byte[]> onFrame, Action<NetPeer, string> onClosed)
        {
            lock (_q)
            {
                if (_started) return;
                _started = true;
            }
            _onFrame = onFrame;
            _onClosed = onClosed;
            LastRecvMs = NetUtil.Ms;
            NetUtil.StartThread("read", ReaderLoop);
            NetUtil.StartThread("write", WriterLoop);
        }

        public void NoteRtt(int ms)
        {
            if (ms < 0) ms = 0;
            lock (_rttRing)
            {
                _rttRing[_rttAt] = ms;
                _rttAt = (_rttAt + 1) % _rttRing.Length;
                int best = -1;
                for (int i = 0; i < _rttRing.Length; i++) if (_rttRing[i] >= 0 && (best < 0 || _rttRing[i] < best)) best = _rttRing[i];
                _rttMs = best;
            }
        }

        /// <summary>Small message, fast lane. final = close the connection after it was sent.</summary>
        public bool SendCtl(byte[] frame, bool final)
        {
            bool overflow = false;
            lock (_q)
            {
                if (_closed || ClosingSinceMs != 0) return false;
                CtlItem it; it.Frame = frame; it.Final = final;
                _ctl.Enqueue(it);
                _ctlBytes += frame.Length;
                if (final) ClosingSinceMs = NetUtil.Ms;
                if (_ctlBytes > MaxCtlBytes || _ctl.Count > MaxCtlFrames) overflow = true;
            }
            if (overflow) { Close("bên kia nhận quá chậm, hàng đợi gửi đã đầy"); return false; }
            _wake.Set();
            return true;
        }

        public bool SendCtl(byte[] frame) { return SendCtl(frame, false); }

        public bool SendBulk(INetBulk item)
        {
            lock (_q)
            {
                if (_closed || ClosingSinceMs != 0) return false;
                _bulk.AddLast(item);
                _bulkHeld += item.HeldBytes;
            }
            _wake.Set();
            return true;
        }

        public long BulkHeldBytes { get { lock (_q) return _bulkHeld; } }

        public bool HasBulk { get { lock (_q) return _bulk.Count > 0; } }

        /// <summary>Removes what is still waiting of one transfer.</summary>
        public void DropBulk(int xid)
        {
            lock (_q)
            {
                LinkedListNode<INetBulk> n = _bulk.First;
                while (n != null)
                {
                    LinkedListNode<INetBulk> next = n.Next;
                    if (n.Value.Xid == xid)
                    {
                        if (!n.Value.Done) _bulkHeld -= n.Value.HeldBytes;
                        _bulk.Remove(n);
                    }
                    n = next;
                }
            }
        }

        /// <summary>Closes the socket. The reader thread then reports the end to the service.</summary>
        public void Close(string reason)
        {
            lock (_q)
            {
                if (_closed) return;
                _closed = true;
                _closeReason = reason;
                _ctl.Clear();
                _bulk.Clear();
                _ctlBytes = 0;
                _bulkHeld = 0;
            }
            NetUtil.CloseQuietly(Sock);
            _wake.Set();
            bool started;
            lock (_q) started = _started;
            if (!started)
            {
                // never started: nobody would report it
                Action<NetPeer, string> h = _onClosed;
                if (h != null) h(this, reason);
            }
        }

        /// <summary>Like a process that was killed: the other side gets a reset, no goodbye.</summary>
        public void Kill()
        {
            try { Sock.LingerState = new LingerOption(true, 0); } catch (Exception) { }
            Close("bị ngắt đột ngột");
        }

        void WriterLoop()
        {
            try
            {
                while (!_closed)
                {
                    if (_frozen != null && _frozen()) { Thread.Sleep(20); continue; }
                    byte[] f = null;
                    bool final = false, bulk = false;
                    int wait = 200;
                    lock (_q)
                    {
                        if (_ctl.Count > 0)
                        {
                            CtlItem it = _ctl.Dequeue();
                            f = it.Frame; final = it.Final;
                            _ctlBytes -= f.Length;
                        }
                        else if (_bulk.Count > 0)
                        {
                            double now = NetUtil.Ms;
                            if (_bulkRate <= 0 || now >= _bulkNextMs)
                            {
                                INetBulk b = _bulk.First.Value;
                                f = b.Next();
                                if (f != null) { bulk = true; _bulkHeld -= b.HeldBytes > f.Length ? f.Length : b.HeldBytes; }
                                if (f == null || b.Done) _bulk.RemoveFirst();
                                if (f == null) wait = 0;
                            }
                            else
                            {
                                wait = (int)Math.Max(1, Math.Min(200, _bulkNextMs - now));
                            }
                        }
                    }
                    if (f == null)
                    {
                        if (wait > 0) _wake.WaitOne(wait);
                        continue;
                    }
                    WriteAll(Sock, f);
                    if (bulk && _bulkRate > 0)
                    {
                        double now = NetUtil.Ms;
                        if (_bulkNextMs < now - 40) _bulkNextMs = now - 40;
                        _bulkNextMs += f.Length * 1000.0 / _bulkRate;
                    }
                    if (final)
                    {
                        // the other side reads the last frame, sees the end and closes; give it two seconds
                        try { Sock.Shutdown(SocketShutdown.Send); } catch (Exception) { }
                        for (int i = 0; i < 100 && !_closed; i++) Thread.Sleep(20);
                        Close("đã gửi lời cuối");
                        return;
                    }
                }
            }
            catch (Exception e)
            {
                Close("không gửi được (" + Describe(e) + ")");
            }
        }

        void ReaderLoop()
        {
            string reason;
            try
            {
                byte[] hdr = new byte[Wire.HeaderBytes];
                while (true)
                {
                    ReadExact(Sock, hdr, Wire.HeaderBytes);
                    if (hdr[0] != Wire.M0 || hdr[1] != Wire.M1) throw new NetProtocolException("không phải gói của HLTPlay");
                    byte type = hdr[2];
                    int len = Wire.GetInt(hdr, 4);
                    int max = !Authed ? Wire.MaxPreAuthFrame : (type == Wire.FileChunk ? Wire.MaxChunkPayload : Wire.MaxCtlFrame);
                    if (type == Wire.Ping || type == Wire.Pong) max = 8;
                    if (len < 0 || len > max) throw new NetProtocolException("gói loại " + type + " dài " + len + " byte, quá giới hạn");
                    byte[] p = new byte[len];
                    if (len > 0) ReadExact(Sock, p, len);
                    while (_frozen != null && _frozen() && !_closed) Thread.Sleep(20);
                    LastRecvMs = NetUtil.Ms;
                    _onFrame(this, type, p);
                }
            }
            catch (NetProtocolException e) { reason = "dữ liệu sai: " + e.Message; }
            catch (EndOfStreamException) { reason = "bên kia đã đóng kết nối"; }
            catch (Exception e) { reason = Describe(e); }
            string given = _closeReason;
            lock (_q) { _closed = true; _ctl.Clear(); _bulk.Clear(); _ctlBytes = 0; _bulkHeld = 0; }
            NetUtil.CloseQuietly(Sock);
            _wake.Set();
            try { _onClosed(this, given ?? reason); } catch (Exception) { }
        }

        public static string Describe(Exception e)
        {
            SocketException se = e as SocketException;
            if (se != null) return "lỗi mạng " + se.SocketErrorCode;
            IOException io = e as IOException;
            if (io != null && io.InnerException is SocketException) return "lỗi mạng " + ((SocketException)io.InnerException).SocketErrorCode;
            if (e is ObjectDisposedException) return "kết nối đã đóng";
            return e.GetType().Name + ": " + e.Message;
        }

        // ---- plain blocking helpers, also used for the first exchange before the threads exist
        public static void WriteAll(Socket s, byte[] f)
        {
            int at = 0;
            while (at < f.Length)
            {
                int n = s.Send(f, at, f.Length - at, SocketFlags.None);
                if (n <= 0) throw new EndOfStreamException();
                at += n;
            }
        }

        public static void ReadExact(Socket s, byte[] buf, int count)
        {
            int at = 0;
            while (at < count)
            {
                int n = s.Receive(buf, at, count - at, SocketFlags.None);
                if (n <= 0) throw new EndOfStreamException();
                at += n;
            }
        }

        public static byte[] ReadFrame(Socket s, int maxLen, out byte type)
        {
            byte[] hdr = new byte[Wire.HeaderBytes];
            ReadExact(s, hdr, Wire.HeaderBytes);
            if (hdr[0] != Wire.M0 || hdr[1] != Wire.M1) throw new NetProtocolException("không phải gói của HLTPlay");
            type = hdr[2];
            int len = Wire.GetInt(hdr, 4);
            if (len < 0 || len > maxLen) throw new NetProtocolException("gói dài " + len + " byte, quá giới hạn");
            byte[] p = new byte[len];
            if (len > 0) ReadExact(s, p, len);
            return p;
        }

        /// <summary>Connect with a time limit. Returns null and sets refused when the other PC answered "nothing listens there".</summary>
        public static Socket Connect(string ip, int port, int timeoutMs, out bool refused)
        {
            refused = false;
            IPAddress addr;
            if (!NetUtil.ParseIp(ip, out addr) || port < 1 || port > 65535) return null;
            Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                IAsyncResult ar = s.BeginConnect(addr, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(Math.Max(50, timeoutMs)))
                {
                    NetUtil.CloseQuietly(s);
                    return null;
                }
                s.EndConnect(ar);
                return s;
            }
            catch (SocketException e)
            {
                refused = e.SocketErrorCode == SocketError.ConnectionRefused;
                NetUtil.CloseQuietly(s);
                return null;
            }
            catch (Exception)
            {
                NetUtil.CloseQuietly(s);
                return null;
            }
        }
    }
}
