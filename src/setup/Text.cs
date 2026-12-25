// Text.cs : small text helpers shared by all parts (part: setup).
// C# 5 only. Note: this class is called Text inside namespace DeCheLan, so write System.Text.StringBuilder in full here.
using System;
using System.Globalization;
using System.Security.Cryptography;

namespace DeCheLan
{
    public static class Text
    {
        public const int GameNameMax = 15;
        public const string GameNameFallback = "Nguoi choi";

        /// <summary>Removes Vietnamese (and other Latin) diacritics: "Đặng Hiếu" -> "Dang Hieu". Non-Latin letters stay as they are.</summary>
        public static string StripDiacritics(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string d;
            try { d = s.Normalize(System.Text.NormalizationForm.FormD); }
            catch (ArgumentException) { d = s; }                      // broken surrogate pairs
            var sb = new System.Text.StringBuilder(d.Length);
            for (int i = 0; i < d.Length; i++)
            {
                char c = d[i];
                UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(c);
                if (cat == UnicodeCategory.NonSpacingMark || cat == UnicodeCategory.EnclosingMark) continue;
                switch (c)
                {
                    case '\u0110': sb.Append('D'); break;             // Đ
                    case '\u0111': sb.Append('d'); break;             // đ
                    case '\u00D0': sb.Append('D'); break;             // Ð (eth, often typed instead of Đ)
                    case '\u00F0': sb.Append('d'); break;
                    case '\u0189': sb.Append('D'); break;             // African D, looks the same
                    case '\u00DF': sb.Append("ss"); break;
                    case '\u00C6': sb.Append("AE"); break;
                    case '\u00E6': sb.Append("ae"); break;
                    case '\u00D8': sb.Append('O'); break;
                    case '\u00F8': sb.Append('o'); break;
                    case '\u0141': sb.Append('L'); break;
                    case '\u0142': sb.Append('l'); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        /// <summary>Name the game can show: ASCII, no diacritics, 1..15 characters, never empty.</summary>
        public static string ToGameName(string nickname)
        {
            string s = StripDiacritics(nickname);
            var sb = new System.Text.StringBuilder(s.Length);
            bool space = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c) || c == '\u00A0') { space = sb.Length > 0; continue; }
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || "_-.[]()!*+=@#^~'".IndexOf(c) >= 0;
                if (!ok) continue;                                    // other scripts, emoji, % " \ and control characters are dropped
                if (space) { sb.Append(' '); space = false; }
                sb.Append(c);
            }
            string r = sb.ToString();
            if (r.Length > GameNameMax) r = r.Substring(0, GameNameMax).TrimEnd();
            if (r.Length == 0) r = GameNameFallback;
            return r;
        }

        /// <summary>Match clock: 270000 -> "4:30", 3870000 -> "1:04:30". Negative values count as 0.</summary>
        public static string Clock(int ms)
        {
            if (ms < 0) ms = 0;
            int total = ms / 1000;
            int h = total / 3600, m = total / 60 % 60, s = total % 60;
            if (h > 0) return h.ToString(CultureInfo.InvariantCulture) + ":" + m.ToString("00", CultureInfo.InvariantCulture) + ":" + s.ToString("00", CultureInfo.InvariantCulture);
            return m.ToString(CultureInfo.InvariantCulture) + ":" + s.ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>Same clock without diacritics and colon problems, for texts inside the game: "4:30".</summary>
        public static string ClockAscii(int ms) { return Clock(ms); }

        public static string Hex(byte[] data)
        {
            if (data == null) return "";
            const string digits = "0123456789abcdef";
            var c = new char[data.Length * 2];
            for (int i = 0; i < data.Length; i++) { c[2 * i] = digits[data[i] >> 4]; c[2 * i + 1] = digits[data[i] & 15]; }
            return new string(c);
        }

        public static string Sha1Hex(byte[] data) { return Sha1Hex(data, 0, data == null ? 0 : data.Length); }

        public static string Sha1Hex(byte[] data, int offset, int count)
        {
            if (data == null) return "";
            using (SHA1 sha = SHA1.Create()) return Hex(sha.ComputeHash(data, offset, count));
        }

        /// <summary>Random lower-case hex text with the given number of digits.</summary>
        public static string NewId(int hexDigits)
        {
            if (hexDigits < 1) hexDigits = 1;
            var b = new byte[(hexDigits + 1) / 2];
            using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(b);
            return Hex(b).Substring(0, hexDigits);
        }

        public static string NewMatchId() { return NewId(8); }
        public static string NewClientId() { return NewId(32); }

        public static bool IsHex(string s, int digits)
        {
            if (s == null || s.Length != digits) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            }
            return true;
        }

        /// <summary>8 lower-case hex digits.</summary>
        public static bool IsMatchId(string s) { return IsHex(s, 8); }

        /// <summary>Tag of a save name: only a..z, at most 8 letters; anything else is removed.</summary>
        public static string CleanTag(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return "";
            var sb = new System.Text.StringBuilder();
            foreach (char c0 in tag)
            {
                char c = char.ToLowerInvariant(c0);
                if (c >= 'a' && c <= 'z' && sb.Length < 8) sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>"lan_&lt;matchId&gt;_&lt;attempt, 2 digits&gt;&lt;tag&gt;_" : GameLaunch.SavePrefix. Null when matchId or attempt is not valid.</summary>
        public static string SavePrefix(string matchId, int attempt, string tag)
        {
            if (!IsMatchId(matchId) || attempt < 1 || attempt > 99) return null;
            return "lan_" + matchId + "_" + attempt.ToString("00", CultureInfo.InvariantCulture) + CleanTag(tag) + "_";
        }

        /// <summary>File name of one slot: slot is '0'..'9', 'x', 'k' or 'i'.</summary>
        public static string SaveFileName(string matchId, int attempt, string tag, char slot)
        {
            string p = SavePrefix(matchId, attempt, tag);
            if (p == null || !IsSaveSlot(slot)) return null;
            return p + slot + ".gmx";
        }

        public static bool IsSaveSlot(char c) { return (c >= '0' && c <= '9') || c == 'x' || c == 'k' || c == 'i'; }

        /// <summary>Takes a file name (no folder) apart. False when it is not one of our save names.</summary>
        public static bool ParseSaveName(string fileName, out string matchId, out int attempt, out string tag, out char slot)
        {
            matchId = null; attempt = 0; tag = ""; slot = '\0';
            if (fileName == null) return false;
            string f = fileName.ToLowerInvariant();
            // lan_ + 8 hex + _ + 2 digits + tag + _ + slot + .gmx
            if (f.Length < 4 + 8 + 1 + 2 + 1 + 1 + 4 || !f.StartsWith("lan_", StringComparison.Ordinal) || !f.EndsWith(".gmx", StringComparison.Ordinal)) return false;
            string id = f.Substring(4, 8);
            if (!IsMatchId(id) || f[12] != '_') return false;
            if (!char.IsDigit(f[13]) || !char.IsDigit(f[14]) || f[13] > '9' || f[14] > '9') return false;
            int a = (f[13] - '0') * 10 + (f[14] - '0');
            if (a < 1) return false;
            int end = f.Length - 4;                                   // index of ".gmx"
            if (end - 2 < 15 || f[end - 2] != '_') return false;
            char s = f[end - 1];
            if (!IsSaveSlot(s)) return false;
            string t = f.Substring(15, end - 2 - 15);
            if (t.Length > 8) return false;
            for (int i = 0; i < t.Length; i++) if (t[i] < 'a' || t[i] > 'z') return false;
            matchId = id; attempt = a; tag = t; slot = s;
            return true;
        }

        /// <summary>"490 KB", "1,2 MB" (Vietnamese decimal comma).</summary>
        public static string SizeText(long bytes)
        {
            if (bytes < 0) bytes = 0;
            if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            if (bytes < 1024 * 1024) return ((bytes + 512) / 1024).ToString(CultureInfo.InvariantCulture) + " KB";
            double mb = bytes / (1024.0 * 1024.0);
            return mb.ToString(mb < 10 ? "0.0" : "0", CultureInfo.InvariantCulture).Replace('.', ',') + " MB";
        }

        public static string KindName(GameKind kind)
        {
            switch (kind)
            {
                case GameKind.HD: return "HD";
                case GameKind.R2R: return "R2R";
                default: return "chưa rõ";
            }
        }

        /// <summary>Unit data group as a player can read it.</summary>
        public static string GroupName(string group)
        {
            if (group == "n") return "chuẩn";
            if (group == "a") return "GPlay (a)";
            if (group == "r") return "Choson (r)";
            if (string.IsNullOrEmpty(group)) return "chưa rõ";
            return "riêng (" + group + ")";
        }

        /// <summary>First line of a text, cut to a length that fits a log line or a small label.</summary>
        public static string Short(string s, int max)
        {
            if (s == null) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            if (max > 1 && s.Length > max) s = s.Substring(0, max - 1) + "…";
            return s;
        }
    }
}
