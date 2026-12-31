// ContractsStats.cs : what a match counted: kills, villagers, ages, population over time. Read from the game while it runs, shown afterwards.
using System;
using System.Collections.Generic;

namespace DeCheLan
{
    public sealed class PlayerStats
    {
        public int Number;                              // player number in the match
        public string Name;
        public string Id;                               // player code (PlayerKey), null = unknown or a computer player
        public int Civ;                                 // 1..16 as in the game (StatsRules.CivName), 0 = unknown
        public int Color;                               // 1..8, see Ui.PlayerBrush
        public int Team;                                // 1.. = players who are allied with each other, by lowest number; 0 = on his own
        public int Result;                              // 0 = open, 1 = won, 2 = lost or resigned
        public int Kills, Razings, Losses, Techs, Gold, Score;
        public int Villagers, VillagersHigh;            // now, and the most at one time
        public int Population, PopulationHigh;
        public int Explored;                            // percent of the map, 0 = unknown (matches from before 0.3.17)
        public int ToolMs, BronzeMs, IronMs;            // match clock when the age was REACHED, 0 = never; see StatsRules.ClickMs
        public byte[] History;                          // population, one value every StatsRules.SampleMs of the match clock
        internal PlayerStats Copy() { return (PlayerStats)MemberwiseClone(); }
    }

    public sealed class MatchStats                      // never changed after it was handed out
    {
        public string MatchId;
        public int Attempt;
        public int TimeMs;                              // match clock of these numbers
        public DateTime TakenUtc;
        public bool Final;                              // somebody lost, resigned or quit: the match counts as over, these numbers stay as they are
        public bool Alone;                              // one person only (perhaps with computer players): not shown in the history, not sent
        public List<PlayerStats> Players = new List<PlayerStats>();
    }

    /// <summary>The game driver implements this next to IGameDriver.</summary>
    public interface IGameStats
    {
        MatchStats Stats { get; }                       // newest numbers of the match of the last Launch; null = none (yet). Stays after the game was closed.
    }

    /// <summary>All matches of this PC, the own player code, the web page of the group that counts them. Implemented next to IApp.</summary>
    public interface IAppHistory
    {
        string PlayerId { get; }                        // never changes; null = none
        List<MatchStats> History();                     // newest first; reads files
        void ConnectSite(string link);                  // the link of the group, null = stop; from then on the 4 against 4 are sent there by themselves
    }

    public sealed class SiteState { public bool On, Linked; public int Waiting, Sent; public string Host, Text; }

    /// <summary>One "C": the same two sides one match after the other, until one of them has won four.</summary>
    public static class StatsRules
    {
        /// <summary>The sides of a match, the one with player 1 first.</summary>
        public static List<List<PlayerStats>> Sides(MatchStats m)
        {
            List<List<PlayerStats>> l = new List<List<PlayerStats>>();
            foreach (PlayerStats p in m.Players)
            {
                List<PlayerStats> own = p.Team == 0 ? null : l.Find(delegate(List<PlayerStats> s) { return s[0].Team == p.Team; });
                if (own == null) l.Add(own = new List<PlayerStats>());
                own.Add(p);
            }
            return l;
        }

        public static string NamesOf(List<PlayerStats> side) { return string.Join(", ", side.ConvertAll(delegate(PlayerStats p) { return p.Name; }).ToArray()); }

        /// <summary>Nobody has killed anything: given up at once or made anew, does not count.</summary>
        public static bool Counts(MatchStats m) { return m.Players.Exists(delegate(PlayerStats p) { return p.Kills > 0; }); }

        /// <summary>The record for the web page of the group (docs/FACTS.md "Match history and the page of the group") as JSON, or null when it is not one: 4 against 4, ended, "me" took part.</summary>
        public static string ForSite(MatchStats m, string me)
        {
            List<List<PlayerStats>> s = Sides(m);
            if (!m.Final || me == null || s.Count != 2 || s[0].Count != 4 || s[1].Count != 4 || !m.Players.Exists(delegate(PlayerStats p) { return p.Id == me; })) return null;
            string id;                                  // from the match alone: the PCs may know different player codes, and the server must see one match
            using (System.Security.Cryptography.SHA256 h = System.Security.Cryptography.SHA256.Create())
                id = BitConverter.ToString(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(m.MatchId))).Replace("-", "").ToLowerInvariant().Substring(0, 32);
            System.Text.StringBuilder b = new System.Text.StringBuilder("{\"id\":\"" + id + "\",\"t\":" + (long)(m.TakenUtc.AddMilliseconds(-m.TimeMs) - new DateTime(1970, 1, 1)).TotalSeconds + ",\"dur\":" + m.TimeMs / 1000 + ",\"p\":[");
            for (int t = 0; t < 2; t++)
                foreach (PlayerStats p in s[t])
                {
                    if (b[b.Length - 1] != '[') b.Append(',');
                    b.Append("{\"id\":\"" + p.Id + "\",\"n\":\"");
                    foreach (char c in p.Name ?? "") if (c == '"' || c == '\\' || c < 32 || c > 126) b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c);
                    b.Append("\",\"team\":" + (t + 1) + ",\"ci\":" + p.Civ + ",\"res\":" + p.Result + ",\"k\":" + p.Kills + ",\"lo\":" + p.Losses + ",\"ra\":" + p.Razings + ",\"v\":" + p.VillagersHigh + ",\"te\":" + p.Techs + ",\"g\":" + p.Gold
                        + ",\"a2\":" + p.ToolMs + ",\"a3\":" + p.BronzeMs + ",\"a4\":" + p.IronMs + ",\"pop\":" + p.PopulationHigh + ",\"lp\":" + p.Population + (p.Explored > 0 ? ",\"x\":" + p.Explored : "") + ",\"sc\":" + p.Score + "}");
                }
            return b.Append("]}").ToString();
        }

        static readonly string[] Civs = { null, "Egyptian", "Greek", "Babylonian", "Assyrian", "Minoan", "Hittite", "Phoenician", "Sumerian", "Persian", "Shang", "Yamato", "Choson", "Roman", "Carthaginian", "Palmyran", "Macedonian" };
        public static string CivName(int civ) { return civ > 0 && civ < Civs.Length ? Civs[civ] : null; }

        public const int SampleMs = 15000;
        static readonly int[] ResearchMs = { 120000, 140000, 160000 };      // Tool, Bronze, Iron: the same in every empires.dat we have seen

        /// <summary>"Kích": the moment the button was pressed = age reached minus research time. age = 2, 3, 4. Null = never, or the match began in that age.</summary>
        public static int? ClickMs(PlayerStats p, int age)
        {
            int at = age == 2 ? p.ToolMs : age == 3 ? p.BronzeMs : p.IronMs, r = ResearchMs[age - 2];
            return at >= r ? at - r : (int?)null;
        }

        /// <summary>The first who is out ends the match, his whole team has lost. me = player whose game says so. The others have won when only two sides played.</summary>
        public static MatchStats End(MatchStats s, int me, bool lost)
        {
            MatchStats r = new MatchStats { MatchId = s.MatchId, Attempt = s.Attempt, TimeMs = s.TimeMs, TakenUtc = s.TakenUtc, Final = true };
            PlayerStats own = null; List<int> sides = new List<int>();
            foreach (PlayerStats p in s.Players)
            {
                PlayerStats c = p.Copy(); r.Players.Add(c);
                if (c.Number == me) own = c;
                int side = c.Team > 0 ? c.Team : -c.Number;
                if (!sides.Contains(side)) sides.Add(side);
            }
            if (own == null) return r;
            foreach (PlayerStats p in r.Players)
            {
                bool with = p == own || (sides.Count > 1 && own.Team > 0 && p.Team == own.Team);
                if (with) p.Result = lost ? 2 : 1;
                else if (sides.Count == 2) p.Result = lost ? 1 : 2;
            }
            return r;
        }

        /// <summary>Which of two ends of the same match counts: the earlier one; at the same time (resigned during a pause) the one whose first loser has the lower number.</summary>
        public static bool Earlier(MatchStats a, MatchStats b)
        {
            return a.TimeMs != b.TimeMs ? a.TimeMs < b.TimeMs : FirstLoser(a) < FirstLoser(b);
        }

        static int FirstLoser(MatchStats s) { int n = 99; foreach (PlayerStats p in s.Players) if (p.Result == 2) n = Math.Min(n, p.Number); return n; }

        // ---- who says that a match is over (since 0.3.14). The game of every PC holds the result of every player, so a PC that is in the match asks its own game.
        public const int EndOwn = 0, EndTold = 1, EndOld = 2;       // the own game ; a client that only tells real ends ; a client before 0.3.14, where a look at the score screen could count as "lost"
        public const int ClaimClockMs = 8000;           // an end told by another PC: so much match time the own game has to show it, else it was none
        public const int ClaimNearMs = 15000;           // ... or to take a player out, so long before or after it was told

        /// <summary>Clients from 0.3.14 on tell an end only when their own game shows one.</summary>
        public static bool Trusted(string app) { Version v; return app != null && Version.TryParse(app, out v) && v >= new Version(0, 3, 14); }

        /// <summary>The lowest number of a player who has lost or resigned as these numbers of a running match show it; 0 = nobody. "not" = players that do not count.</summary>
        public static int Loser(MatchStats s, ICollection<int> not)
        {
            int n = 0;
            foreach (PlayerStats p in s.Players) if (p.Result == 2 && (not == null || !not.Contains(p.Number)) && (n == 0 || p.Number < n)) n = p.Number;
            return n;
        }

        /// <summary>Do two ends of one match name the same winners and losers?</summary>
        public static bool SameResults(MatchStats a, MatchStats b)
        {
            if (a.Players.Count != b.Players.Count) return false;
            foreach (PlayerStats p in a.Players)
            {
                PlayerStats q = b.Players.Find(delegate(PlayerStats x) { return x.Number == p.Number; });
                if (q == null || q.Result != p.Result) return false;
            }
            return true;
        }

        public static int Samples(List<PlayerStats> ps)
        {
            int n = 0;
            foreach (PlayerStats p in ps) if (p.History != null) n = Math.Max(n, p.History.Length);
            return n;
        }

        public static int At(PlayerStats p, int sample) { return p.History != null && sample >= 0 && sample < p.History.Length ? p.History[sample] : 0; }

        /// <summary>Share of every player in the whole population at one sample of the timeline, in percent, same order as "ps"; whole numbers that add up to 100.
        /// All 0 when nobody has anything. sample = -1: the end of the match.</summary>
        public static int[] Shares(List<PlayerStats> ps, int sample)
        {
            if (sample < 0) sample = Samples(ps) - 1;
            int[] r = new int[ps.Count]; int all = 0, left = 100;
            foreach (PlayerStats p in ps) all += At(p, sample);
            if (all == 0) return r;
            for (int k = 0; k < r.Length; k++) { r[k] = At(ps[k], sample) * 100 / all; left -= r[k]; }
            for (; left > 0; left--)                    // the rest goes to the largest fractions
            {
                int best = 0;
                for (int k = 1; k < r.Length; k++) if (At(ps[k], sample) * 100 - r[k] * all > At(ps[best], sample) * 100 - r[best] * all) best = k;
                r[best]++;
            }
            return r;
        }

        /// <summary>32 hex digits.</summary>
        public static bool IsCode(string s)
        {
            if (s == null || s.Length != 32) return false;
            foreach (char c in s) if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            return true;
        }

        /// <summary>For numbers that come from another PC or from a file.</summary>
        public static bool Valid(MatchStats s)
        {
            if (s == null || s.MatchId == null || s.MatchId.Length > 64 || s.TimeMs <= 0 || s.Players == null || s.Players.Count == 0 || s.Players.Count > 8) return false;
            foreach (PlayerStats p in s.Players)
                if (p == null || p.Name == null || p.Name.Length > 64 || (p.Id != null && !IsCode(p.Id)) || p.Color < 1 || p.Color > 8 || p.Civ < 0 || p.Civ > 16 || (p.History != null && p.History.Length > 20000)) return false;
            return true;
        }
    }
}
