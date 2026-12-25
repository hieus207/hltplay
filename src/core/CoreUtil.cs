// CoreUtil.cs : helpers of the core: deep copies of the contract types and Vietnamese text pieces.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace DeCheLan
{
    public static class CoreUtil
    {
        // ------------------------------------------------------------------ deep copy
        /// <summary>Copy of a contract object (public fields, lists, arrays). The copy shares nothing with the original.</summary>
        public static T Copy<T>(T value) where T : class
        {
            return (T)CopyObject(value, 0);
        }

        static object CopyObject(object v, int depth)
        {
            if (v == null) return null;
            Type t = v.GetType();
            if (t == typeof(string) || t.IsValueType) return v;
            if (depth > 24) return null;
            if (t.IsArray)
            {
                Array a = (Array)v;
                Array b = Array.CreateInstance(t.GetElementType(), a.Length);
                for (int i = 0; i < a.Length; i++) b.SetValue(CopyObject(a.GetValue(i), depth + 1), i);
                return b;
            }
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>))
            {
                IList src = (IList)v;
                IList dst = (IList)Activator.CreateInstance(t);
                for (int i = 0; i < src.Count; i++) dst.Add(CopyObject(src[i], depth + 1));
                return dst;
            }
            object o;
            try { o = Activator.CreateInstance(t); }
            catch { return v; }
            foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
                f.SetValue(o, CopyObject(f.GetValue(v), depth + 1));
            return o;
        }

        // ------------------------------------------------------------------ ids and hashes
        public static string Sha1Hex(byte[] data)
        {
            if (data == null) return "";
            using (SHA1 sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(data);
                StringBuilder sb = new StringBuilder(40);
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        public static string NewHex(int digits)
        {
            byte[] b = new byte[(digits + 1) / 2];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            StringBuilder sb = new StringBuilder(digits + 1);
            for (int i = 0; i < b.Length; i++) sb.Append(b[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString().Substring(0, digits);
        }

        public static string SavePrefix(string matchId, int attempt, string tag)
        {
            return "lan_" + matchId + "_" + attempt.ToString("00", CultureInfo.InvariantCulture) + (tag ?? "") + "_";
        }

        public static bool SameText(string a, string b)
        {
            return string.Equals(a ?? "", b ?? "", StringComparison.Ordinal);
        }

        public static int ParseInt(string s, int fallback)
        {
            int n;
            if (s != null && int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            return fallback;
        }

        // ------------------------------------------------------------------ texts
        /// <summary>"4:30" ; over an hour "1:04:30".</summary>
        public static string Clock(int ms)
        {
            if (ms < 0) ms = 0;
            int s = ms / 1000;
            int h = s / 3600, m = (s / 60) % 60, sec = s % 60;
            if (h > 0) return h.ToString(CultureInfo.InvariantCulture) + ":" + m.ToString("00", CultureInfo.InvariantCulture) + ":" + sec.ToString("00", CultureInfo.InvariantCulture);
            return m.ToString(CultureInfo.InvariantCulture) + ":" + sec.ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>"Tùng" ; "Tùng và Nam" ; "Tùng, Nam và Hải".</summary>
        public static string Names(IList<string> names)
        {
            if (names == null || names.Count == 0) return "";
            if (names.Count == 1) return names[0];
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < names.Count; i++)
            {
                if (i > 0) sb.Append(i == names.Count - 1 ? " và " : ", ");
                sb.Append(names[i]);
            }
            return sb.ToString();
        }

        public static string Name(Member m)
        {
            if (m == null) return "một người";
            if (!string.IsNullOrEmpty(m.Nickname)) return m.Nickname;
            return "người ở ghế " + m.Seat.ToString(CultureInfo.InvariantCulture);
        }

        public static string GroupName(string g)
        {
            if (string.IsNullOrEmpty(g)) return "chưa rõ";
            if (g == "n") return "bản gốc";
            if (g == "a") return "bản GPlay (a)";
            if (g == "r") return "bản Choson (r)";
            if (g.StartsWith("x:", StringComparison.Ordinal)) return "bản lạ " + g.Substring(2);
            return g;
        }

        public static string KindName(GameKind k)
        {
            if (k == GameKind.HD) return "HD";
            if (k == GameKind.R2R) return "R2R";
            return "chưa rõ";
        }

        const string VnFrom = "àáạảãâầấậẩẫăằắặẳẵèéẹẻẽêềếệểễìíịỉĩòóọỏõôồốộổỗơờớợởỡùúụủũưừứựửữỳýỵỷỹđ";
        const string VnTo   = "aaaaaaaaaaaaaaaaaeeeeeeeeeeeiiiiiooooooooooooooooouuuuuuuuuuuyyyyyd";

        /// <summary>Name inside the game: ASCII, no diacritics, 1..15 characters. The game fonts have no Vietnamese letters.</summary>
        public static string GameName(string nickname)
        {
            StringBuilder sb = new StringBuilder();
            string s = (nickname ?? "").Normalize(NormalizationForm.FormC);
            for (int i = 0; i < s.Length && sb.Length < 15; i++)
            {
                char c = s[i];
                bool upper = char.IsUpper(c);
                char low = char.ToLowerInvariant(c);
                int at = VnFrom.IndexOf(low);
                if (at >= 0) { c = VnTo[at]; if (upper) c = char.ToUpperInvariant(c); }
                if (c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_' || c == '-' || c == ' ' || c == '.') sb.Append(c);
            }
            string r = sb.ToString().Trim();
            return r.Length == 0 ? "Nguoi choi" : r;
        }

        public static Member FindMember(RoomState room, string id)
        {
            if (room == null || id == null) return null;
            for (int i = 0; i < room.Members.Count; i++)
                if (room.Members[i].Id == id) return room.Members[i];
            return null;
        }

        public static string NameOf(RoomState room, string id)
        {
            return Name(FindMember(room, id));
        }

        public static bool IsGameAlive(GamePhase p)
        {
            return p != GamePhase.None && p != GamePhase.Closed && p != GamePhase.Crashed && p != GamePhase.Finished && p != GamePhase.Failed;
        }

        public static bool IsInMatch(GamePhase p)
        {
            return p == GamePhase.Playing || p == GamePhase.Paused;
        }

        public static bool IsBeforeMatch(GamePhase p)
        {
            return p == GamePhase.Starting || p == GamePhase.Menu || p == GamePhase.WaitingTurn || p == GamePhase.Joining || p == GamePhase.InLobby || p == GamePhase.Loading;
        }
    }
}
