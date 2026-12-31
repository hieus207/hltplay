// GameStats.cs : reads what the game itself counts for every player (read only). Layout: FACTS "Statistics".
using System;
using System.Collections.Generic;

namespace DeCheLan.GameCtl
{
    public static class GameStats
    {
        const uint WorldCount = 0x3c, PlScore = 0x34, PlName = 0x44, PlAttr = 0x50, PlResult = 0x80, PlColor = 0x10c, PlHistory = 0x840, PlDiplomacy = 0x8c, PlCiv = 0x109;
        const uint ColorIndex = 0x26, ScoreTotal = 0x1c;
        const int AtLiving = 11, AtOwned = 19, AtKills = 20, AtTechs = 21, AtExplored = 22, AtVillagers = 37, AtRazings = 43, AtGold = 49, AttrCount = 50;
        const int Ally = 2;                             // PlDiplomacy: one int per player number: 1 himself, 2 ally, 3 neutral, 4 enemy

        /// <summary>Null when something does not look like a match. "last" = the reading before, for the highest values (also from the match this one continues).</summary>
        public static MatchStats Read(GameProc p, uint world, MatchStats last)
        {
            int n = p.I16(world + WorldCount), clock = (int)p.U32(world + GameRules.WorldClock);
            uint list = p.U32(world + GameRules.WorldPlayers);
            if (n < 2 || n > 9 || clock <= 0 || list == 0) return null;
            int[][] dip = new int[n][];
            MatchStats s = new MatchStats { TimeMs = clock, TakenUtc = DateTime.UtcNow };
            for (int i = 1; i < n; i++)                 // 0 = nature
            {
                uint pl = p.U32(list + (uint)(4 * i));
                byte[] at = pl == 0 ? null : p.TryRead(p.U32(pl + PlAttr), 4 * AttrCount), res = pl == 0 ? null : p.TryRead(pl + PlResult, 1);
                string name = pl == 0 ? null : p.CStr(p.U32(pl + PlName), 32);
                if (at == null || res == null || string.IsNullOrEmpty(name)) return null;
                int color = p.I16(p.U32(pl + PlColor) + ColorIndex);
                PlayerStats x = new PlayerStats { Number = i, Name = name, Color = color >= 0 && color < 8 ? color + 1 : 8, Result = res[0] == 1 || res[0] == 2 ? res[0] : 0 };
                x.Kills = Int(at, AtKills); x.Razings = Int(at, AtRazings); x.Techs = Int(at, AtTechs); x.Gold = Int(at, AtGold);
                x.Villagers = Int(at, AtVillagers); x.Population = Int(at, AtLiving); x.Explored = Math.Min(100, Int(at, AtExplored));
                x.Losses = Math.Max(0, Int(at, AtOwned) - x.Population);        // the way the game does it (0x4f247d)
                x.Score = (int)p.U32(p.U32(pl + PlScore) + ScoreTotal);
                byte[] civ = p.TryRead(pl + PlCiv, 1); x.Civ = civ != null && civ[0] <= 16 ? civ[0] : 0;
                History(p, p.U32(pl + PlHistory), x);
                PlayerStats o = Of(last, i);
                x.VillagersHigh = Math.Max(x.Villagers, o == null ? 0 : o.VillagersHigh);
                x.PopulationHigh = Math.Max(x.Population, o == null ? 0 : o.PopulationHigh);
                foreach (byte b in x.History) if (b > x.PopulationHigh) x.PopulationHigh = b;
                byte[] d = p.TryRead(pl + PlDiplomacy, 4 * n);
                dip[i] = new int[n];
                if (d != null) Buffer.BlockCopy(d, 0, dip[i], 0, 4 * n);
                s.Players.Add(x);
            }
            Teams(s.Players, dip);
            return s;
        }

        /// <summary>Allies are who both call each other ally.</summary>
        public static void Teams(List<PlayerStats> ps, int[][] dip)
        {
            int next = 1;
            foreach (PlayerStats a in ps)
            {
                if (a.Team == 0)
                    foreach (PlayerStats b in ps)
                        if (b.Number != a.Number && b.Team == 0 && dip[a.Number][b.Number] == Ally && dip[b.Number][a.Number] == Ally) { a.Team = next; b.Team = next; }
                if (a.Team == next) next++;
            }
        }

        static PlayerStats Of(MatchStats s, int number)
        {
            if (s != null) foreach (PlayerStats p in s.Players) if (p.Number == number) return p;
            return null;
        }

        static int Int(byte[] at, int index)
        {
            float f = BitConverter.ToSingle(at, 4 * index);
            return f > 0 && f < 1e7 ? (int)f : 0;       // also false for NaN
        }

        static void History(GameProc p, uint h, PlayerStats x)
        {
            x.History = new byte[0];
            if (h == 0) return;
            uint n = p.U32(h + 0xc), e = p.U32(h + 4);
            if (n > 0 && n < 8000) x.History = p.TryRead(p.U32(h), (int)n) ?? x.History;
            for (int i = 0; e != 0 && i < 64; i++)      // events: byte kind, sample, match clock, next
            {
                byte[] b = p.TryRead(e, 16);
                if (b == null) return;
                int at = BitConverter.ToInt32(b, 8);
                if (b[0] == 0 && x.ToolMs == 0) x.ToolMs = at;
                else if (b[0] == 1 && x.BronzeMs == 0) x.BronzeMs = at;
                else if (b[0] == 2 && x.IronMs == 0) x.IronMs = at;
                e = BitConverter.ToUInt32(b, 12);
            }
        }
    }
}
