// Group code <-> ZeroTier network id.
// The network is an "ad-hoc IPv4" network of ZeroTier (node/Network.cpp, requestConfiguration): ff AA hhhhhhhhhh 01.
// No controller and no account: every PC computes the same configuration from the id. AA = first number of all addresses,
// the 10 hex digits are our 40 random bits, shown to the players as 8 characters.
using System;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace DeCheLan
{
    internal static class GroupCode
    {
        public const int Octet = 29;                    // 29.0.0.0/8: ZeroTier accepts it without allowGlobal; not used by Radmin (26), Hamachi (25) or home networks
        const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";     // no I, L, O, U

        public static string New()
        {
            var b = new byte[5];
            using (var rng = new RNGCryptoServiceProvider())
            {
                ulong v;
                do { rng.GetBytes(b); v = 0; foreach (byte x in b) v = (v << 8) | x; } while (v == 0);
                return Format(v);
            }
        }

        static string Format(ulong v)
        {
            var sb = new StringBuilder();
            for (int i = 7; i >= 0; i--) { sb.Append(Alphabet[(int)((v >> (5 * i)) & 31)]); if (i == 4) sb.Append('-'); }
            return sb.ToString();
        }

        static bool TryParse(string text, out ulong v)
        {
            v = 0; int n = 0;
            if (text == null || text.Length > 64) return false;
            foreach (char c0 in text.ToUpperInvariant())
            {
                char c = c0;
                if (c == ' ' || c == '-' || c == '\u2013' || c == '\u2014' || c == '_' || c == '\t' || c == '\r' || c == '\n' || c == '\u00a0' || c == '\ufeff') continue;
                if (c == 'O') c = '0'; else if (c == 'I' || c == 'L') c = '1';
                int d = Alphabet.IndexOf(c);
                if (d < 0 || ++n > 8) return false;
                v = (v << 5) | (uint)d;
            }
            return n == 8 && v != 0;
        }

        /// <summary>"7k3f 9qx2" -> "7K3F-9QX2"; null when it is no code.</summary>
        public static string Normalize(string text) { ulong v; return TryParse(text, out v) ? Format(v) : null; }

        public static string NetworkId(string code)
        {
            ulong v;
            if (!TryParse(code, out v)) return null;
            return "ff" + Octet.ToString("x2") + v.ToString("x10") + "01";
        }

        /// <summary>Is this a network that our client could have joined? Everything else belongs to the user and is never touched.</summary>
        public static bool IsOurs(string networkId)
        {
            return networkId != null && networkId.Length == 16
                && networkId.StartsWith("ff" + Octet.ToString("x2"), StringComparison.OrdinalIgnoreCase)
                && networkId.EndsWith("01", StringComparison.Ordinal);
        }

        /// <summary>In such a network the address is AA + the last three bytes of the ZeroTier node address.</summary>
        public static string IpOfNode(string nodeAddress)
        {
            ulong a;
            if (nodeAddress == null || nodeAddress.Length != 10 || !ulong.TryParse(nodeAddress, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a)) return null;
            return Octet + "." + ((a >> 16) & 255) + "." + ((a >> 8) & 255) + "." + (a & 255);
        }

        public static bool IsGroupIp(string ip)
        {
            IPAddress a;
            return ip != null && IPAddress.TryParse(ip, out a) && a.GetAddressBytes().Length == 4 && a.GetAddressBytes()[0] == Octet;
        }
    }
}
