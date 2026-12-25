// SaveStore.cs : the lan_* save files of the game folder and the MatchRecord files of the profile.
// File names: see the comment above ISaveStore in Contracts.cs. Only files with exactly that form AND our own tag are ever
// written, replaced or deleted; every other file of the savegame folder is never touched.
// A game under Program Files cannot write its savegame folder: Windows then redirects the writes of the old game to
// %LOCALAPPDATA%\VirtualStore\<path without drive>\savegame. This store reads both places (the redirected file wins, as it
// does for the game) and writes there itself when the real folder is write protected. See FolderProblem.
// C# 5 only.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DeCheLan
{
    /// <summary>Walks a raw deflate stream to its end without keeping the output (only the first bytes), so that a
    /// file that was cut off while it was written is recognised for sure.</summary>
    internal sealed class SetupInflate
    {
        sealed class Stop : Exception { }

        readonly byte[] _in;
        int _pos, _bitBuf, _bitCnt;
        readonly byte[] _head;
        long _out;

        SetupInflate(byte[] data, byte[] head) { _in = data; _head = head; }

        /// <summary>True when the stream is complete. head receives the first bytes of the output, outLen its whole length.</summary>
        public static bool Check(byte[] data, byte[] head, out long outLen)
        {
            outLen = 0;
            if (data == null || data.Length < 2) return false;
            var z = new SetupInflate(data, head);
            try
            {
                z.Run();
                outLen = z._out;
                return true;
            }
            catch (Stop) { outLen = z._out; return false; }
            catch (IndexOutOfRangeException) { outLen = z._out; return false; }
        }

        int Bits(int need)
        {
            long val = _bitBuf;
            while (_bitCnt < need)
            {
                if (_pos >= _in.Length) throw new Stop();
                val |= (long)_in[_pos++] << _bitCnt;
                _bitCnt += 8;
            }
            _bitBuf = (int)(val >> need);
            _bitCnt -= need;
            return (int)(val & ((1L << need) - 1));
        }

        sealed class Huff { public short[] Count = new short[16]; public short[] Symbol; public Huff(int n) { Symbol = new short[n]; } }

        int Decode(Huff h)
        {
            int code = 0, first = 0, index = 0;
            for (int len = 1; len <= 15; len++)
            {
                code |= Bits(1);
                int count = h.Count[len];
                if (code - count < first) return h.Symbol[index + (code - first)];
                index += count;
                first += count;
                first <<= 1;
                code <<= 1;
            }
            throw new Stop();
        }

        static int Construct(Huff h, short[] length, int off, int n)
        {
            for (int i = 0; i <= 15; i++) h.Count[i] = 0;
            for (int s = 0; s < n; s++) h.Count[length[off + s]]++;
            if (h.Count[0] == n) return 0;
            int left = 1;
            for (int len = 1; len <= 15; len++)
            {
                left <<= 1;
                left -= h.Count[len];
                if (left < 0) return left;
            }
            var offs = new short[16];
            for (int len = 1; len < 15; len++) offs[len + 1] = (short)(offs[len] + h.Count[len]);
            for (int s = 0; s < n; s++)
                if (length[off + s] != 0) h.Symbol[offs[length[off + s]]++] = (short)s;
            return left;
        }

        static readonly short[] Lens = { 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258 };
        static readonly short[] Lext = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0 };
        static readonly short[] Dists = { 1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577 };
        static readonly short[] Dext = { 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13 };
        static readonly short[] Order = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 };

        void Codes(Huff lencode, Huff distcode)
        {
            while (true)
            {
                int symbol = Decode(lencode);
                if (symbol < 256)
                {
                    if (_out < _head.Length) _head[_out] = (byte)symbol;
                    _out++;
                    continue;
                }
                if (symbol == 256) return;
                symbol -= 257;
                if (symbol >= 29) throw new Stop();
                int len = Lens[symbol] + Bits(Lext[symbol]);
                symbol = Decode(distcode);
                if (symbol >= 30) throw new Stop();
                int dist = Dists[symbol] + Bits(Dext[symbol]);
                if (dist > _out) throw new Stop();
                if (_out >= _head.Length) { _out += len; continue; }
                while (len-- > 0)
                {
                    if (_out < _head.Length) _head[_out] = _head[_out - dist];
                    _out++;
                }
            }
        }

        void Run()
        {
            Huff fixedLen = null, fixedDist = null;
            int last;
            do
            {
                last = Bits(1);
                int type = Bits(2);
                if (type == 0)
                {
                    _bitBuf = 0; _bitCnt = 0;
                    if (_pos + 4 > _in.Length) throw new Stop();
                    int len = _in[_pos] | (_in[_pos + 1] << 8);
                    if (_in[_pos + 2] != (~len & 0xff) || _in[_pos + 3] != ((~len >> 8) & 0xff)) throw new Stop();
                    _pos += 4;
                    if (_pos + len > _in.Length) throw new Stop();
                    for (int i = 0; i < len && _out + i < _head.Length; i++) _head[_out + i] = _in[_pos + i];
                    _pos += len;
                    _out += len;
                }
                else if (type == 1)
                {
                    if (fixedLen == null)
                    {
                        var l = new short[288 + 30];
                        int s = 0;
                        for (; s < 144; s++) l[s] = 8;
                        for (; s < 256; s++) l[s] = 9;
                        for (; s < 280; s++) l[s] = 7;
                        for (; s < 288; s++) l[s] = 8;
                        for (s = 0; s < 30; s++) l[288 + s] = 5;
                        fixedLen = new Huff(288); fixedDist = new Huff(30);
                        Construct(fixedLen, l, 0, 288);
                        Construct(fixedDist, l, 288, 30);
                    }
                    Codes(fixedLen, fixedDist);
                }
                else if (type == 2)
                {
                    int nlen = Bits(5) + 257, ndist = Bits(5) + 1, ncode = Bits(4) + 4;
                    if (nlen > 286 || ndist > 30) throw new Stop();
                    var lengths = new short[320];
                    int index;
                    for (index = 0; index < ncode; index++) lengths[Order[index]] = (short)Bits(3);
                    for (; index < 19; index++) lengths[Order[index]] = 0;
                    var lencode = new Huff(288);
                    var distcode = new Huff(30);
                    if (Construct(lencode, lengths, 0, 19) != 0) throw new Stop();
                    index = 0;
                    while (index < nlen + ndist)
                    {
                        int symbol = Decode(lencode);
                        if (symbol < 16) lengths[index++] = (short)symbol;
                        else
                        {
                            short len = 0;
                            int repeat;
                            if (symbol == 16)
                            {
                                if (index == 0) throw new Stop();
                                len = lengths[index - 1];
                                repeat = 3 + Bits(2);
                            }
                            else if (symbol == 17) repeat = 3 + Bits(3);
                            else repeat = 11 + Bits(7);
                            if (index + repeat > nlen + ndist) throw new Stop();
                            while (repeat-- > 0) lengths[index++] = len;
                        }
                    }
                    if (lengths[256] == 0) throw new Stop();
                    int err = Construct(lencode, lengths, 0, nlen);
                    if (err < 0 || (err > 0 && nlen - lencode.Count[0] != 1)) throw new Stop();
                    err = Construct(distcode, lengths, nlen, ndist);
                    if (err < 0 || (err > 0 && ndist - distcode.Count[0] != 1)) throw new Stop();
                    Codes(lencode, distcode);
                }
                else throw new Stop();
            } while (last == 0);
        }
    }

    public sealed class SaveStore : ISaveStore
    {
        const long MaxSaveBytes = 64L * 1024 * 1024;
        const int HeadBytes = 64;
        static readonly TimeSpan FreshFile = TimeSpan.FromMinutes(10);   // Prune never deletes anything younger
        static readonly TimeSpan UnreadableFile = TimeSpan.FromDays(1), RecordAlone = TimeSpan.FromDays(1);

        readonly string _profile, _tag, _matchDir;
        readonly object _gate = new object();
        string _gameDir, _saveDir, _twinDir, _ownDir;
        GameKind _kind;
        bool _kindKnown;

        sealed class Cached { public long Size, Ticks; public SaveInfo Info; }
        readonly Dictionary<string, Cached> _cache = new Dictionary<string, Cached>(StringComparer.OrdinalIgnoreCase);
        sealed class CachedMatch { public string Stamp; public MatchRecord Record; }
        readonly Dictionary<string, CachedMatch> _matches = new Dictionary<string, CachedMatch>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Tests only: folder that plays the role of the VirtualStore copy of the savegame folder.</summary>
        internal string TwinOverride;

        /// <summary>Vietnamese text of the last thing that went wrong in Import, Protect, WriteMatch or ReadBytes; null = fine.</summary>
        public string LastError { get; private set; }

        public SaveStore(string profileDir, string saveTag)
        {
            _profile = SetupFiles.NormalizeDir(profileDir) ?? SettingsStore.DefaultProfileDir();
            _tag = Text.CleanTag(saveTag);
            _matchDir = Path.Combine(_profile, "matches");
            SetupLog.SetFileIfUnset(Path.Combine(_profile, "setup.log"));
        }

        public void SetGameDir(string dir)
        {
            lock (_gate)
            {
                string d = SetupFiles.NormalizeDir(dir);
                if (SetupFiles.SamePath(d, _gameDir)) return;
                _gameDir = d;
                _kindKnown = false;
                Folders();
            }
        }

        public void SetSaveDir(string dir)
        {
            lock (_gate)
            {
                string d = SetupFiles.NormalizeDir(dir);
                if (d == _ownDir) return;
                _ownDir = d;
                Folders();
            }
        }

        void Folders()
        {
            _saveDir = _ownDir ?? (_gameDir == null ? null : Path.Combine(_gameDir, "savegame"));
            _twinDir = _saveDir == null ? null : VirtualTwin(_saveDir);
            _cache.Clear();
            SetupLog.Write("saves", "thư mục lưu: " + (_saveDir ?? "(chưa có)") + (_twinDir != null ? " ; Windows chuyển hướng sang: " + _twinDir : ""));
        }

        /// <summary>Where Windows redirects writes of an old program for this folder; null when the folder is not in a protected place.</summary>
        internal static string VirtualTwin(string dir)
        {
            try
            {
                if (dir == null || dir.Length < 4 || dir[1] != ':') return null;
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(local)) return null;
                bool prot = false;
                foreach (string v in new[] { "ProgramW6432", "ProgramFiles", "ProgramFiles(x86)", "ProgramData", "SystemRoot" })
                {
                    string root = Environment.GetEnvironmentVariable(v);
                    if (string.IsNullOrEmpty(root)) continue;
                    root = root.TrimEnd('\\') + "\\";
                    if (dir.StartsWith(root, StringComparison.OrdinalIgnoreCase)) prot = true;
                }
                if (!prot) return null;
                return Path.Combine(Path.Combine(local, "VirtualStore"), dir.Substring(3));
            }
            catch (Exception) { return null; }
        }

        string Twin { get { return TwinOverride ?? _twinDir; } }

        /// <summary>Null = saves can be written normally. Else one Vietnamese sentence for the player.</summary>
        public string FolderProblem
        {
            get
            {
                lock (_gate)
                {
                    if (_saveDir == null) return "Chưa chọn thư mục game nên chưa có chỗ lưu trận.";
                    bool? can = Directory.Exists(_saveDir) ? SetupAccess.CanCreateFiles(_saveDir) : SetupAccess.CanCreateFiles(_gameDir);
                    if (can != false) return null;
                    if (_ownDir != null) return "Thư mục lưu trận " + _ownDir + " không cho ghi. Hãy chọn thư mục khác trong phần Cài đặt.";
                    if (Twin != null)
                        return "Thư mục savegame của game không cho ghi (game nằm trong thư mục được Windows bảo vệ). Các bản lưu sẽ nằm ở " + Twin + ". Muốn gọn hơn, hãy chép cả thư mục game ra chỗ khác, ví dụ D:\\Game, rồi chọn lại.";
                    return "Thư mục savegame của game không cho ghi nên không lưu được trận để chơi tiếp. Hãy chép cả thư mục game ra chỗ khác, ví dụ D:\\Game, rồi chọn lại.";
                }
            }
        }

        // ------------------------------------------------------------------ reading
        GameKind LocalKind()
        {
            if (_kindKnown) return _kind;
            _kindKnown = true;
            _kind = GameKind.Unknown;
            try
            {
                List<string> notes;
                GameInstall g = GameInspector.Inspect(_gameDir, out notes);
                if (g.Problem == null) _kind = g.Kind;
            }
            catch (Exception) { }
            return _kind;
        }

        /// <summary>Looks at the bytes of a save. Null when they are no complete save of the game.</summary>
        internal static SaveInfo Parse(byte[] data)
        {
            if (data == null || data.Length < 64) return null;
            var head = new byte[HeadBytes];
            long outLen;
            if (!SetupInflate.Check(data, head, out outLen)) return null;
            if (outLen < 1024) return null;
            if (head[0] != 'V' || head[1] != 'E' || head[2] != 'R' || head[3] != ' ') return null;
            int players = BitConverter.ToInt16(head, 51);
            if (players < 2 || players > 9) return null;
            uint clock = BitConverter.ToUInt32(head, 12);
            if (clock > int.MaxValue) return null;
            var s = new SaveInfo();
            s.Hash = Text.Sha1Hex(data);
            s.WorldTimeMs = (int)clock;
            s.Size = data.Length;
            return s;
        }

        SaveInfo Load(string path)
        {
            FileInfo fi;
            try { fi = new FileInfo(path); if (!fi.Exists) return null; }
            catch (Exception) { return null; }
            long size = fi.Length, ticks = fi.LastWriteTimeUtc.Ticks;
            Cached c;
            if (_cache.TryGetValue(path, out c) && c.Size == size && c.Ticks == ticks) return c.Info;
            if (size > MaxSaveBytes) return null;
            byte[] data = SetupFiles.ReadShared(path, MaxSaveBytes);
            if (data == null || data.Length != size) return null;      // locked or growing: look again next time
            SaveInfo s = Parse(data);
            bool young = (DateTime.UtcNow - fi.LastWriteTimeUtc).TotalSeconds < 5;
            if (s == null)
            {
                if (!young) _cache[path] = new Cached { Size = size, Ticks = ticks, Info = null };   // may still be in the middle of being written
                return null;
            }
            s.File = path;
            s.WrittenUtc = fi.LastWriteTimeUtc;
            string id, tag; int attempt; char slot;
            if (Text.ParseSaveName(Path.GetFileName(path), out id, out attempt, out tag, out slot))
            {
                s.MatchId = id;
                s.Attempt = attempt;
                s.AtDrop = slot == 'x';
                bool own = (slot >= '0' && slot <= '9') || slot == 'x';
                s.Kind = own && InOwnDirs(path) ? LocalKind() : GameKind.Unknown;
            }
            _cache[path] = new Cached { Size = size, Ticks = ticks, Info = s };
            return s;
        }

        bool InOwnDirs(string path)
        {
            string d = Path.GetDirectoryName(path);
            return SetupFiles.SamePath(d, _saveDir) || SetupFiles.SamePath(d, Twin);
        }

        static SaveInfo Copy(SaveInfo s)
        {
            if (s == null) return null;
            var c = new SaveInfo();
            c.Hash = s.Hash; c.MatchId = s.MatchId; c.Attempt = s.Attempt; c.File = s.File; c.Kind = s.Kind;
            c.WorldTimeMs = s.WorldTimeMs; c.WrittenUtc = s.WrittenUtc; c.Size = s.Size; c.AtDrop = s.AtDrop; c.Match = s.Match;
            return c;
        }

        sealed class Named { public string Path, MatchId; public int Attempt; public char Slot; public DateTime TimeUtc; }

        /// <summary>All files with our name form and our tag, from the savegame folder and its redirected twin (the twin wins).</summary>
        List<Named> OwnFiles(out bool complete)
        {
            complete = true;
            var byName = new Dictionary<string, Named>(StringComparer.OrdinalIgnoreCase);
            foreach (string dir in new[] { _saveDir, Twin })
            {
                if (dir == null) continue;
                string[] files;
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    files = Directory.GetFiles(dir, "lan_*.gmx");
                }
                catch (Exception e)
                {
                    complete = false;
                    SetupLog.Write("saves", "không đọc được " + dir + ": " + e.Message);
                    continue;
                }
                foreach (string f in files)
                {
                    string name = Path.GetFileName(f);
                    string id, tag; int attempt; char slot;
                    if (!Text.ParseSaveName(name, out id, out attempt, out tag, out slot) || tag != _tag) continue;
                    var n = new Named { Path = f, MatchId = id, Attempt = attempt, Slot = slot };
                    try { n.TimeUtc = File.GetLastWriteTimeUtc(f); } catch (Exception) { n.TimeUtc = DateTime.UtcNow; }
                    byName[name] = n;
                }
            }
            return new List<Named>(byName.Values);
        }

        static int SlotRank(char slot) { return slot == 'k' ? 0 : slot == 'i' ? 1 : slot == 'x' ? 3 : 2; }

        public List<SaveInfo> List()
        {
            lock (_gate)
            {
                if (_saveDir == null) return new List<SaveInfo>();
                bool complete;
                List<Named> files = OwnFiles(out complete);
                return Offered(files, complete);
            }
        }

        /// <summary>The saves that are offered and kept: usable for everybody, each content once, SaveLimits.</summary>
        List<SaveInfo> Offered(List<Named> files, bool complete)
        {
            var result = new List<SaveInfo>();
            var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var byMatch = new Dictionary<string, List<SaveInfo>>();
            var rank = new Dictionary<SaveInfo, int>();
            foreach (Named n in files)
            {
                live.Add(n.Path);
                SaveInfo s = Load(n.Path);
                if (s == null) continue;
                List<SaveInfo> l;
                if (!byMatch.TryGetValue(s.MatchId, out l)) byMatch[s.MatchId] = l = new List<SaveInfo>();
                s = Copy(s);
                rank[s] = SlotRank(n.Slot);
                l.Add(s);
            }
            if (complete)
            {
                var gone = new List<string>();
                foreach (string k in _cache.Keys) if (!live.Contains(k) && InOwnDirs(k)) gone.Add(k);
                foreach (string k in gone) _cache.Remove(k);
            }
            var groups = new List<List<SaveInfo>>();
            foreach (var kv in byMatch)
            {
                MatchRecord rec = ReadMatchLocked(kv.Key);
                var keep = new List<SaveInfo>();
                var hashes = new Dictionary<string, SaveInfo>();
                kv.Value.Sort(delegate(SaveInfo a, SaveInfo b) { return rank[a].CompareTo(rank[b]); });
                foreach (SaveInfo s in kv.Value)
                {
                    // saves written after somebody was lost in the last attempt are not for everybody
                    if (!MatchRecord.Allows(rec, s)) continue;
                    if (hashes.ContainsKey(s.Hash)) continue;      // the same save in two slots (protected copy, received copy)
                    hashes[s.Hash] = s;
                    s.Match = rec;
                    keep.Add(s);
                }
                if (keep.Count == 0) continue;
                keep.Sort(delegate(SaveInfo a, SaveInfo b)
                {
                    int c = b.Attempt.CompareTo(a.Attempt);
                    if (c == 0) c = b.WorldTimeMs.CompareTo(a.WorldTimeMs);
                    if (c == 0) c = b.WrittenUtc.CompareTo(a.WrittenUtc);
                    if (c == 0) c = string.CompareOrdinal(a.File, b.File);
                    return c;
                });
                groups.Add(keep);
            }
            groups.Sort(delegate(List<SaveInfo> a, List<SaveInfo> b)
            {
                int c = Newest(b).CompareTo(Newest(a));
                return c != 0 ? c : string.CompareOrdinal(a[0].MatchId, b[0].MatchId);
            });
            foreach (List<SaveInfo> g in groups)
                for (int i = 0; i < g.Count && i < SaveLimits.PerMatch && result.Count < SaveLimits.Total; i++) result.Add(g[i]);
            return result;
        }

        static DateTime Newest(List<SaveInfo> l)
        {
            DateTime t = DateTime.MinValue;
            foreach (SaveInfo s in l) if (s.WrittenUtc > t) t = s.WrittenUtc;
            return t;
        }

        public SaveInfo Inspect(string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            lock (_gate)
            {
                try
                {
                    SaveInfo s = Copy(Load(Path.GetFullPath(file)));
                    if (s != null && s.MatchId != null) s.Match = ReadMatchLocked(s.MatchId);
                    return s;
                }
                catch (Exception) { return null; }
            }
        }

        public byte[] ReadBytes(SaveInfo save)
        {
            if (save == null || string.IsNullOrEmpty(save.File)) return null;
            byte[] data = SetupFiles.ReadShared(save.File, MaxSaveBytes);
            if (data == null) { LastError = "Không đọc được file lưu " + Path.GetFileName(save.File) + "."; return null; }
            if (!string.IsNullOrEmpty(save.Hash) && !string.Equals(Text.Sha1Hex(data), save.Hash, StringComparison.OrdinalIgnoreCase))
            {
                LastError = "File lưu " + Path.GetFileName(save.File) + " đã bị game ghi đè bằng bản mới hơn.";
                SetupLog.Write("saves", "ReadBytes: " + save.File + " không còn đúng mã " + save.Hash);
                return null;
            }
            return data;
        }

        // ------------------------------------------------------------------ writing
        /// <summary>Writes one of our files: into the savegame folder, or into its redirected twin when Windows protects the folder.</summary>
        string WriteOwn(string name, byte[] data)
        {
            if (_saveDir == null) { LastError = "Chưa chọn thư mục game nên chưa có chỗ lưu trận."; return null; }
            string id, tag; int attempt; char slot;
            if (!Text.ParseSaveName(name, out id, out attempt, out tag, out slot) || tag != _tag) { LastError = "Tên file lưu không hợp lệ: " + name; return null; }
            Exception first = null;
            foreach (string dir in new[] { _saveDir, Twin })
            {
                if (dir == null) continue;
                string path = Path.Combine(dir, name);
                try
                {
                    SetupFiles.WriteAtomic(path, path + ".tmp", null, data);
                    // a copy in the twin hides the file of the real folder from the game: there must be one truth only
                    if (SetupFiles.SamePath(dir, _saveDir) && Twin != null)
                    {
                        string shadow = Path.Combine(Twin, name);
                        try { if (File.Exists(shadow)) File.Delete(shadow); } catch (Exception) { }
                    }
                    _cache.Remove(path);
                    LastError = null;
                    SetupLog.Write("saves", "đã ghi " + path + " (" + data.Length + " byte)");
                    return path;
                }
                catch (Exception e)
                {
                    if (first == null) first = e;
                    try { File.Delete(path + ".tmp"); } catch (Exception) { }
                }
            }
            LastError = "Không ghi được file lưu vào " + _saveDir + " (" + (first == null ? "?" : first.Message) + "). Hãy chọn thư mục lưu khác trong phần Cài đặt.";
            SetupLog.Write("saves", "LỖI ghi " + name + ": " + first);
            return null;
        }

        public SaveInfo Import(byte[] data, MatchRecord match, int attempt)
        {
            lock (_gate)
            {
                if (match == null || !Text.IsMatchId(match.MatchId) || attempt < 1 || attempt > 99) { LastError = "Thông tin trận của file lưu nhận được không hợp lệ."; return null; }
                if (data == null || data.Length > MaxSaveBytes || Parse(data) == null)
                {
                    LastError = "File lưu nhận được bị hỏng hoặc không phải file lưu của game.";
                    SetupLog.Write("saves", "Import: dữ liệu không hợp lệ (" + (data == null ? 0 : data.Length) + " byte) cho trận " + match.MatchId);
                    return null;
                }
                string path = WriteOwn(Text.SaveFileName(match.MatchId, attempt, _tag, 'i'), data);
                if (path == null) return null;
                if (ReadMatchLocked(match.MatchId) == null) WriteMatchLocked(match);
                SaveInfo s = Copy(Load(path));
                if (s != null) s.Match = ReadMatchLocked(match.MatchId) ?? match;
                return s;
            }
        }

        public SaveInfo Protect(SaveInfo save)
        {
            lock (_gate)
            {
                if (save == null || string.IsNullOrEmpty(save.File)) { LastError = "Không có file lưu để giữ lại."; return null; }
                string id, tag; int attempt; char slot;
                if (!Text.ParseSaveName(Path.GetFileName(save.File), out id, out attempt, out tag, out slot) || tag != _tag)
                {
                    LastError = "File " + Path.GetFileName(save.File) + " không phải file lưu của chương trình.";
                    return null;
                }
                if (slot == 'k') return Copy(Load(save.File));
                byte[] data = SetupFiles.ReadShared(save.File, MaxSaveBytes);
                SaveInfo parsed = data == null ? null : Parse(data);
                if (parsed == null || (!string.IsNullOrEmpty(save.Hash) && !string.Equals(parsed.Hash, save.Hash, StringComparison.OrdinalIgnoreCase)))
                {
                    LastError = "File lưu " + Path.GetFileName(save.File) + " đã đổi hoặc đang hỏng nên không giữ lại được.";
                    SetupLog.Write("saves", "Protect: " + save.File + " không còn dùng được");
                    return null;
                }
                string path = WriteOwn(Text.SaveFileName(id, attempt, _tag, 'k'), data);
                if (path == null) return null;
                SaveInfo s = Copy(Load(path));
                if (s != null) { s.Match = ReadMatchLocked(id); s.Kind = save.Kind; }
                return s;
            }
        }

        // ------------------------------------------------------------------ match records (profile folder)
        string MatchPath(string matchId) { return Path.Combine(_matchDir, matchId + ".json"); }

        public void WriteMatch(MatchRecord match)
        {
            lock (_gate) WriteMatchLocked(match);
        }

        void WriteMatchLocked(MatchRecord m)
        {
            if (m == null || !Text.IsMatchId(m.MatchId)) { LastError = "Thông tin trận không hợp lệ."; return; }
            try
            {
                var d = new Dictionary<string, object>();
                d["matchId"] = m.MatchId;
                d["roomName"] = m.RoomName;
                d["startedUtc"] = m.StartedUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
                d["dataGroup"] = m.DataGroup;
                d["attempt"] = m.Attempt;
                d["droppedAtMs"] = m.DroppedAtMs; d["dropSaveMs"] = m.DropSaveMs;
                var past = new List<object>();
                if (m.Past != null)
                    foreach (DropMark k in m.Past)
                    { var kd = new Dictionary<string, object>(); kd["attempt"] = k.Attempt; kd["droppedAtMs"] = k.DroppedAtMs; kd["dropSaveMs"] = k.DropSaveMs; past.Add(kd); }
                d["past"] = past;
                var players = new List<object>();
                if (m.Players != null)
                    foreach (SavePlayer p in m.Players)
                    {
                        if (p == null) continue;
                        var pd = new Dictionary<string, object>();
                        pd["number"] = p.Number; pd["memberId"] = p.MemberId; pd["nickname"] = p.Nickname; pd["civ"] = p.Civ; pd["color"] = p.Color; pd["team"] = p.Team;
                        players.Add(pd);
                    }
                d["players"] = players;
                string path = MatchPath(m.MatchId);
                SetupFiles.WriteAtomic(path, path + ".tmp", null, new UTF8Encoding(false).GetBytes(SetupJson.Write(d) + "\r\n"));
                _matches.Remove(m.MatchId);
                SetupLog.Write("saves", "đã ghi thông tin trận " + m.MatchId + " lần " + m.Attempt + (m.DroppedAtMs > 0 ? ", rớt lúc " + Text.Clock(m.DroppedAtMs) : ""));
            }
            catch (Exception e)
            {
                LastError = "Không ghi được thông tin trận vào " + _matchDir + " (" + e.Message + ").";
                SetupLog.Write("saves", "LỖI ghi thông tin trận " + m.MatchId + ": " + e.Message);
            }
        }

        public MatchRecord ReadMatch(string matchId)
        {
            lock (_gate) return ReadMatchLocked(matchId);
        }

        MatchRecord ReadMatchLocked(string matchId)
        {
            if (!Text.IsMatchId(matchId)) return null;
            string path = MatchPath(matchId);
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) { _matches.Remove(matchId); return null; }
                string stamp = fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
                CachedMatch cm;
                if (_matches.TryGetValue(matchId, out cm) && cm.Stamp == stamp) return CopyMatch(cm.Record);
                byte[] b = SetupFiles.ReadShared(path, 1024 * 1024);
                if (b == null) return null;
                var d = SetupJson.Parse(new UTF8Encoding(false).GetString(b)) as IDictionary<string, object>;
                if (d == null || SetupJson.Str(d, "matchId") != matchId) return null;
                var m = new MatchRecord();
                m.MatchId = matchId;
                m.RoomName = SetupJson.Str(d, "roomName");
                DateTime t;
                if (DateTime.TryParse(SetupJson.Str(d, "startedUtc"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out t)) m.StartedUtc = t.ToUniversalTime();
                m.DataGroup = SetupJson.Str(d, "dataGroup");
                m.Attempt = SetupJson.Int(d, "attempt", 1);
                m.DroppedAtMs = SetupJson.Int(d, "droppedAtMs", 0); m.DropSaveMs = SetupJson.Int(d, "dropSaveMs", 0);
                List<object> past = SetupJson.Arr(d, "past");
                if (past != null)
                    foreach (object o in past)
                    {
                        var kd = o as IDictionary<string, object>;
                        if (kd != null) m.Past.Add(new DropMark { Attempt = SetupJson.Int(kd, "attempt", 0), DroppedAtMs = SetupJson.Int(kd, "droppedAtMs", 0), DropSaveMs = SetupJson.Int(kd, "dropSaveMs", 0) });
                    }
                List<object> players = SetupJson.Arr(d, "players");
                if (players != null)
                    foreach (object o in players)
                    {
                        var pd = o as IDictionary<string, object>;
                        if (pd == null) continue;
                        var p = new SavePlayer();
                        p.Number = SetupJson.Int(pd, "number", 0);
                        p.MemberId = SetupJson.Str(pd, "memberId");
                        p.Nickname = SetupJson.Str(pd, "nickname");
                        p.Civ = SetupJson.Str(pd, "civ"); p.Color = SetupJson.Int(pd, "color", 0); p.Team = SetupJson.Int(pd, "team", 0);
                        m.Players.Add(p);
                    }
                _matches[matchId] = new CachedMatch { Stamp = stamp, Record = m };
                return CopyMatch(m);
            }
            catch (Exception e)
            {
                SetupLog.Write("saves", "thông tin trận " + matchId + " không đọc được: " + e.Message);
                return null;
            }
        }

        static MatchRecord CopyMatch(MatchRecord m)
        {
            var c = new MatchRecord();
            c.MatchId = m.MatchId; c.RoomName = m.RoomName; c.StartedUtc = m.StartedUtc; c.DataGroup = m.DataGroup; c.Attempt = m.Attempt; c.DroppedAtMs = m.DroppedAtMs; c.DropSaveMs = m.DropSaveMs;
            foreach (DropMark k in m.Past) c.Past.Add(new DropMark { Attempt = k.Attempt, DroppedAtMs = k.DroppedAtMs, DropSaveMs = k.DropSaveMs });
            foreach (SavePlayer p in m.Players) c.Players.Add(new SavePlayer { Number = p.Number, MemberId = p.MemberId, Nickname = p.Nickname, Civ = p.Civ, Color = p.Color, Team = p.Team });
            return c;
        }

        // ------------------------------------------------------------------ pruning
        // Deleted: own files that List() does not offer. Never deleted: files whose name is not exactly our form, files with
        // another tag, anything outside the savegame folder and its twin, files younger than 10 minutes (a match that is running
        // or was just interrupted) and files that cannot be read (perhaps only locked) before they are a day old.
        public void Prune()
        {
            lock (_gate)
            {
                if (_saveDir == null) return;
                bool complete;
                List<Named> files = OwnFiles(out complete);
                if (!complete) return;
                var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (SaveInfo s in Offered(files, complete)) keep.Add(s.File);
                DateTime now = DateTime.UtcNow;
                var left = new HashSet<string>();
                int deleted = 0;
                foreach (Named n in files)
                {
                    TimeSpan age = now - n.TimeUtc;
                    bool del = !keep.Contains(n.Path) && age >= FreshFile && (Load(n.Path) != null || age >= UnreadableFile);
                    if (del && DeleteOwn(n.Path)) deleted++;
                    else left.Add(n.MatchId);
                }
                // records of matches that have no file any more
                try
                {
                    if (Directory.Exists(_matchDir))
                        foreach (string f in Directory.GetFiles(_matchDir, "*.json"))
                        {
                            string id = Path.GetFileNameWithoutExtension(f);
                            if (!Text.IsMatchId(id) || left.Contains(id)) continue;
                            if (now - File.GetLastWriteTimeUtc(f) < RecordAlone) continue;
                            File.Delete(f);
                            _matches.Remove(id);
                        }
                }
                catch (Exception) { }
                if (deleted > 0) SetupLog.Write("saves", "dọn bớt " + deleted + " file lưu cũ, còn " + (files.Count - deleted));
            }
        }

        bool DeleteOwn(string path)
        {
            try
            {
                string id, tag; int attempt; char slot;
                if (!InOwnDirs(path) || !Text.ParseSaveName(Path.GetFileName(path), out id, out attempt, out tag, out slot) || tag != _tag) return false;
                File.Delete(path);
                _cache.Remove(path);
                return true;
            }
            catch (Exception e)
            {
                SetupLog.Write("saves", "không xoá được " + path + ": " + e.Message);
                return false;
            }
        }
    }
}
