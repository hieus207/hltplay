// GameLobby.cs : straight into the lobby of the game, without its menus. At the end of its start the game always asks DirectPlay whether a
// lobby program has started it, and goes to "MP Setup Screen" by itself when the answer is yes (FACTS "Straight to the lobby").
// We put our own answer there: who creates the session, its id, the name of the player, the address of the host.
// Until the client says "go" the game waits at that place. Whatever goes wrong: the game shows its main menu and the old way through the menus is walked.
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace DeCheLan.GameCtl
{
    public static class GameLobby
    {
        public const uint At = 0x4262be, Back = 0x426300, No = 0x4262f2, FnNew = 0x5283d0, AppGuid = 0x5493e8;
        public static readonly byte[] Bytes = { 0x8B, 0x10, 0x8D, 0x4C, 0x24, 0x10, 0x51, 0x6A, 0, 0x6A, 0, 0x50, 0xFF, 0x52, 0x20, 0x8B, 0x54, 0x24, 0x10, 0x42, 0x52, 0xE8, 0xF8, 0x20, 0x10, 0 };
        public const int Size = 0x800, OArrived = 0x100, OGo = 0x104, OConn = 0x120, ODesc = 0x150, OName = 0x1b0, OText = 0x200, OAddr = 0x300, OMsg = 0x700;

        static readonly Guid Tcp = new Guid("36E95EE0-8577-11cf-960C-0080C7534E82"), TotalSize = new Guid("1318F560-912C-11d0-9DAA-00A0C90A43CB"),
            Provider = new Guid("07D916C0-E0AF-11cf-9C4E-00A0C905425E"), INet = new Guid("C4A54DA0-E0AF-11cf-9C4E-00A0C905425E");

        /// <summary>Everybody in the room works out the same id of the session from its name.</summary>
        public static Guid SessionId(string sessionName)
        {
            using (MD5 m = MD5.Create()) return new Guid(m.ComputeHash(Encoding.ASCII.GetBytes("DeCheLAN|" + sessionName)));
        }

        public static byte[] Address(string ip)
        {
            List<byte> b = new List<byte>(); byte[] inet = Encoding.ASCII.GetBytes((ip ?? "") + "\0");
            Chunk(b, TotalSize, BitConverter.GetBytes(20 * 3 + 4 + 16 + inet.Length)); Chunk(b, Provider, Tcp.ToByteArray()); Chunk(b, INet, inet);
            return b.ToArray();
        }

        static void Chunk(List<byte> b, Guid type, byte[] data) { b.AddRange(type.ToByteArray()); b.AddRange(BitConverter.GetBytes(data.Length)); b.AddRange(data); }

        /// <summary>Code and data for a block of Size bytes at "at". The window of the game goes on answering while it waits.</summary>
        public static byte[] Block(uint at, uint sleep, uint peek, uint dispatch, byte[] appGuid, bool create, string sessionName, string player, string hostIp)
        {
            GameAsm a = new GameAsm(at);                // esi = the object of the game, edi = where it keeps its lobby pointer: both stay
            a.X("C705", at + OArrived, 1);
            a.L("wait").X("A1", at + OGo).X("83F801").J("0F84", "go").X("83F802").J("0F84", "no");
            a.L("msg").X("6A01 6A00 6A00 6A00 68", at + OMsg).X("B8", peek).X("FFD0 85C0").J("0F84", "nap").X("68", at + OMsg).X("B8", dispatch).X("FFD0").J("E9", "msg");
            a.L("nap").X("6A14 B8", sleep).X("FFD0").J("E9", "wait");
            a.L("no").Rel("E9", No);
            a.L("go").X("6A40").Rel("E8", FnNew).X("83C404 894610 5657 8BF8 BE", at + OConn).X("B9", 10).X("F3A5 5F5E").Rel("E9", Back);
            byte[] code = a.Done(), all = new byte[Size], addr = Address(create ? "" : hostIp);
            if (code.Length > OArrived) throw new InvalidOperationException("lobby code too long");
            code.CopyTo(all, 0);

            Put(all, OConn, 40, create ? 2u : 1u, at + ODesc, at + OName); Tcp.ToByteArray().CopyTo(all, OConn + 16); Put(all, OConn + 32, at + OAddr, (uint)addr.Length);
            Put(all, ODesc, 80, 0x44); SessionId(sessionName).ToByteArray().CopyTo(all, ODesc + 8); appGuid.CopyTo(all, ODesc + 24); Put(all, ODesc + 40, 9, 0, at + OText);
            Put(all, OName, 16, 0, at + OText + 0x80, at + OText + 0x80);
            Encoding.ASCII.GetBytes(sessionName).CopyTo(all, OText); Encoding.ASCII.GetBytes(player).CopyTo(all, OText + 0x80); addr.CopyTo(all, OAddr);
            return all;
        }

        static void Put(byte[] b, int o, params uint[] v) { foreach (uint x in v) { BitConverter.GetBytes(x).CopyTo(b, o); o += 4; } }

        public static byte[] Jump(uint to) { byte[] r = new byte[5]; r[0] = 0xE9; BitConverter.GetBytes(to - (At + 5)).CopyTo(r, 1); return r; }
    }
}
