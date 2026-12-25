// RoomFiles.cs : files (saves) up to 32 MB. They travel in 16 KB pieces on the slow lane of a connection, so small messages pass them.
// A file from one member to another goes through the room host, which passes the pieces on while they arrive.
// The file id is only a label for the program: nothing here ever uses it, or anything else from the network, as a file name.
using System;
using System.Collections.Generic;
using DeCheLan.Net;

namespace DeCheLan
{
    public sealed partial class RoomService
    {
        /// <summary>toMemberId null = every other member. The array must not be changed after the call. A failure comes back as Message of kind FileFailedKind.</summary>
        public void SendFile(string toMemberId, string fileId, byte[] data)
        {
            if (data == null) data = new byte[0];
            string fid = NetUtil.OneLine(fileId, Wire.MaxFileId, "");
            if (data.Length > _o.MaxFileBytes)
            {
                _log.Write("SendFile: \"" + fid + "\" dài " + data.Length + " byte, quá giới hạn " + _o.MaxFileBytes + ". Không gửi.");
                lock (_l) if (!_disposed) PostMessage(toMemberId, FileFailedKind, fid);
                return;
            }
            string sha = NetUtil.Sha1Hex(data);
            lock (_l)
            {
                if (_disposed || _state == null) return;
                WFileBegin b = new WFileBegin();
                b.fid = fid; b.size = data.Length; b.sha = sha;
                if (_mode == Mode.Host)
                {
                    List<string> dests = new List<string>();
                    if (toMemberId == null) dests.AddRange(_peers.Keys); else dests.Add(toMemberId);
                    foreach (string id in dests)
                    {
                        if (id == _memberId) { PostFile(_memberId, fid, data); continue; }
                        NetPeer p = PeerOf(id);
                        if (p == null)
                        {
                            _log.Write("SendFile: " + NetLog.Clean(id, 40) + " không ở trong phòng hoặc đang mất kết nối, không gửi được \"" + fid + "\".");
                            PostMessage(id, FileFailedKind, fid);
                            continue;
                        }
                        WFileBegin nb = new WFileBegin();
                        nb.x = ++_xid; nb.from = _memberId; nb.fid = fid; nb.size = b.size; nb.sha = sha;
                        p.SendBulk(new NetBulkFile(nb.x, nb, data, _o.FileChunkBytes));
                    }
                    _log.Write("Gửi tệp \"" + fid + "\" (" + data.Length + " byte) cho " + dests.Count + " máy.");
                }
                else if (_mode == Mode.Member && _link != null)
                {
                    b.x = ++_xid; b.to = toMemberId; b.all = toMemberId == null;
                    _link.SendBulk(new NetBulkFile(b.x, b, data, _o.FileChunkBytes));
                    _log.Write("Gửi tệp \"" + fid + "\" (" + data.Length + " byte) qua chủ phòng.");
                }
                else
                {
                    _log.Write("SendFile: đang mất kết nối với phòng, không gửi được \"" + fid + "\".");
                    PostMessage(toMemberId, FileFailedKind, fid);
                }
            }
        }

        void Nak(NetPeer via, string to, string by, string fid)
        {
            WFileNak n = new WFileNak();
            n.to = to; n.by = by; n.fid = fid;
            via.SendCtl(Wire.Json(Wire.FileNak, n));
        }

        /// <summary>Host, under the lock: tells the sender of a file that somebody did not get it.</summary>
        void RouteNak(string to, string by, string fid)
        {
            fid = NetUtil.OneLine(fid, Wire.MaxFileId, "");
            if (to == _memberId) PostMessage(by, FileFailedKind, fid);
            else
            {
                NetPeer p = PeerOf(to);
                if (p != null) Nak(p, to, by, fid);
            }
        }

        NetInFile NewIn(int xid, string from, string fid, string sha, int size)
        {
            long held = size;
            foreach (NetPeer q in _all)
            {
                foreach (NetInFile f in q.In.Values) held += f.Buffer.Length;
                foreach (NetRelay r in q.Relay.Values) if (r.Local != null) held += r.Local.Buffer.Length;
            }
            if (held > 3L * _o.MaxFileBytes) return null;
            NetInFile n = new NetInFile();
            n.Xid = xid; n.From = from; n.FileId = fid; n.Sha = sha; n.Buffer = new byte[size]; n.LastMs = NetUtil.Ms;
            return n;
        }

        void OnFileBegin(NetPeer p, WFileBegin b)
        {
            lock (_l)
            {
                bool link = p == _link, member = IsMemberPeer(p);
                if ((!link && !member) || _state == null) return;
                string fid = NetUtil.OneLine(b.fid, Wire.MaxFileId, "");
                string from = link ? (NetUtil.ValidId(b.from) ? b.from : _state.HostId) : p.MemberId;
                bool bad = b.size < 0 || b.size > _o.MaxFileBytes || b.sha == null || b.sha.Length != 40
                           || p.In.ContainsKey(b.x) || p.Relay.ContainsKey(b.x) || p.In.Count + p.Relay.Count >= 4;
                List<NetPeer> dests = new List<NetPeer>();
                bool local = link;
                if (!bad && member)
                {
                    if (b.all) { foreach (NetPeer q in _peers.Values) if (q != p) dests.Add(q); local = true; }
                    else if (b.to == _memberId) local = true;
                    else
                    {
                        NetPeer q = PeerOf(b.to);
                        if (q == null) { Nak(p, from, NetUtil.ValidId(b.to) ? b.to : null, fid); return; }
                        dests.Add(q);
                    }
                }
                NetInFile mine = !bad && local ? NewIn(b.x, from, fid, b.sha, b.size) : null;
                if (bad || (local && mine == null))
                {
                    _log.Noise("Không nhận tệp \"" + fid + "\" (" + b.size + " byte) từ " + p.Where + ": sai kích thước, trùng số, hoặc đang nhận quá nhiều tệp.");
                    Nak(p, from, _memberId, fid);
                    if (dests.Count == 0) return;
                }
                if (dests.Count == 0) { p.In[b.x] = mine; return; }
                NetRelay rl = new NetRelay();
                rl.FileId = fid; rl.Size = b.size; rl.LastMs = NetUtil.Ms; rl.Local = mine;
                foreach (NetPeer q in dests)
                {
                    NetRelay.Leg leg = new NetRelay.Leg();
                    leg.Dest = q; leg.Xid = ++_xid; leg.MemberId = q.MemberId;
                    WFileBegin nb = new WFileBegin();
                    nb.x = leg.Xid; nb.from = from; nb.fid = fid; nb.size = b.size; nb.sha = b.sha;
                    q.SendBulk(new NetBulkFrame(leg.Xid, Wire.Json(Wire.FileBegin, nb)));
                    rl.Legs.Add(leg);
                }
                p.Relay[b.x] = rl;
            }
        }

        static bool Put(NetInFile f, int off, byte[] d, int n)
        {
            if (off != f.Got || n < 0 || f.Got + n > f.Buffer.Length) return false;
            Buffer.BlockCopy(d, 8, f.Buffer, off, n);
            f.Got += n; f.LastMs = NetUtil.Ms;
            return true;
        }

        void AbortLeg(NetRelay.Leg leg)
        {
            leg.Dest.DropBulk(leg.Xid);
            WFileEnd e = new WFileEnd(); e.x = leg.Xid;
            leg.Dest.SendCtl(Wire.Json(Wire.FileAbort, e));
        }

        void OnFileChunk(NetPeer p, byte[] d)
        {
            if (d.Length < 8) return;
            int xid = Wire.GetInt(d, 0), off = Wire.GetInt(d, 4), n = d.Length - 8;
            lock (_l)
            {
                NetInFile f;
                NetRelay rl;
                if (p.In.TryGetValue(xid, out f))
                {
                    if (Put(f, off, d, n)) return;
                    p.In.Remove(xid);
                    _log.Write("Tệp \"" + f.FileId + "\" đến sai thứ tự hoặc dài quá mức đã báo: bỏ.");
                    Nak(p, f.From, _memberId, f.FileId);
                }
                else if (p.Relay.TryGetValue(xid, out rl))
                {
                    if (off != rl.Got || rl.Got + n > rl.Size)
                    {
                        p.Relay.Remove(xid);
                        foreach (NetRelay.Leg leg in rl.Legs) { AbortLeg(leg); Nak(p, p.MemberId, leg.MemberId, rl.FileId); }
                        return;
                    }
                    rl.Got += n; rl.LastMs = NetUtil.Ms;
                    if (rl.Local != null && !Put(rl.Local, off, d, n)) rl.Local = null;
                    for (int i = rl.Legs.Count - 1; i >= 0; i--)
                    {
                        NetRelay.Leg leg = rl.Legs[i];
                        // a member that receives too slowly loses this file; the others are not held up by it
                        if (leg.Dest.Closed || leg.Dest.BulkHeldBytes > _o.MaxBulkQueueBytes)
                        {
                            if (!leg.Dest.Closed) AbortLeg(leg);
                            rl.Legs.RemoveAt(i);
                            _log.Write("Bỏ việc chuyển tệp \"" + rl.FileId + "\" cho " + leg.MemberId + ": máy đó nhận quá chậm hoặc đã mất kết nối.");
                            Nak(p, p.MemberId, leg.MemberId, rl.FileId);
                        }
                        else leg.Dest.SendBulk(new NetBulkFrame(leg.Xid, Wire.Chunk(leg.Xid, off, d, 8, n)));
                    }
                }
            }
        }

        void OnFileEnd(NetPeer p, int x)
        {
            NetInFile done;
            lock (_l)
            {
                NetRelay rl;
                if (p.In.TryGetValue(x, out done)) p.In.Remove(x);
                else if (p.Relay.TryGetValue(x, out rl))
                {
                    p.Relay.Remove(x);
                    foreach (NetRelay.Leg leg in rl.Legs)
                    {
                        WFileEnd e = new WFileEnd(); e.x = leg.Xid;
                        leg.Dest.SendBulk(new NetBulkFrame(leg.Xid, Wire.Json(Wire.FileEnd, e)));
                    }
                    done = rl.Local;
                }
            }
            if (done == null) return;
            bool ok = done.Got == done.Buffer.Length && string.Equals(NetUtil.Sha1Hex(done.Buffer), done.Sha, StringComparison.OrdinalIgnoreCase);
            lock (_l)
            {
                if (_disposed) return;
                if (ok)
                {
                    _log.Write("Đã nhận tệp \"" + done.FileId + "\" (" + done.Got + " byte) từ " + done.From + ", mã kiểm tra đúng.");
                    PostFile(done.From, done.FileId, done.Buffer);
                }
                else
                {
                    _log.Write("Tệp \"" + done.FileId + "\" từ " + done.From + " đến không trọn vẹn (" + done.Got + "/" + done.Buffer.Length + " byte hoặc sai mã kiểm tra): bỏ, báo lại người gửi.");
                    if (p == _link || IsMemberPeer(p)) Nak(p, done.From, _memberId, done.FileId);
                }
            }
        }

        void OnFileAbort(NetPeer p, int x)
        {
            lock (_l)
            {
                NetRelay rl;
                if (p.In.Remove(x)) return;
                if (!p.Relay.TryGetValue(x, out rl)) return;
                p.Relay.Remove(x);
                foreach (NetRelay.Leg leg in rl.Legs) AbortLeg(leg);
            }
        }

        /// <summary>Under the lock: the connection is gone; forget what was arriving on it and what was being passed on to it.</summary>
        void DropPeerFiles(NetPeer p)
        {
            p.In.Clear();
            foreach (NetRelay rl in p.Relay.Values) foreach (NetRelay.Leg leg in rl.Legs) AbortLeg(leg);
            p.Relay.Clear();
            foreach (NetPeer q in _all)
            {
                if (q == p) continue;
                foreach (NetRelay rl in q.Relay.Values)
                    for (int i = rl.Legs.Count - 1; i >= 0; i--)
                        if (rl.Legs[i].Dest == p)
                        {
                            Nak(q, q.MemberId, rl.Legs[i].MemberId, rl.FileId);
                            rl.Legs.RemoveAt(i);
                        }
            }
        }

        void FilesTick(long now)
        {
            foreach (NetPeer p in _all)
            {
                List<int> old = null;
                foreach (KeyValuePair<int, NetInFile> kv in p.In)
                    if (now - kv.Value.LastMs > _o.FileIdleMs) { if (old == null) old = new List<int>(); old.Add(kv.Key); }
                if (old != null) foreach (int x in old) { _log.Write("Tệp \"" + p.In[x].FileId + "\" đứng quá lâu không có dữ liệu: bỏ."); p.In.Remove(x); }
                old = null;
                foreach (KeyValuePair<int, NetRelay> kv in p.Relay)
                    if (now - kv.Value.LastMs > _o.FileIdleMs) { if (old == null) old = new List<int>(); old.Add(kv.Key); }
                if (old != null) foreach (int x in old) { foreach (NetRelay.Leg leg in p.Relay[x].Legs) AbortLeg(leg); p.Relay.Remove(x); }
            }
        }
    }
}
