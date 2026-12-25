// GameAsm.cs : a very small x86 assembler, a port of class Asm in ref/hook.py (same methods, same bytes).
// Opcodes are given as hex text, 32-bit values are appended little endian, jumps to labels are fixed up in Done().
using System;
using System.Collections.Generic;

namespace DeCheLan.GameCtl
{
    public sealed class GameAsm
    {
        readonly uint _base;
        readonly List<byte> _c = new List<byte>();
        readonly Dictionary<string, int> _labels = new Dictionary<string, int>();
        readonly List<KeyValuePair<int, string>> _fix = new List<KeyValuePair<int, string>>();

        public GameAsm(uint baseAddress) { _base = baseAddress; }

        public int Length { get { return _c.Count; } }

        /// <summary>Opcode bytes as hex (spaces allowed), followed by 32-bit values.</summary>
        public GameAsm X(string hex, params uint[] values)
        {
            Hex(hex);
            for (int i = 0; i < values.Length; i++) U32(values[i]);
            return this;
        }

        /// <summary>One more byte (an 8-bit operand).</summary>
        public GameAsm B(int value) { _c.Add((byte)value); return this; }

        /// <summary>call / jmp to an absolute address outside this code.</summary>
        public GameAsm Rel(string op, uint target)
        {
            Hex(op);
            U32(target - (_base + (uint)_c.Count + 4));
            return this;
        }

        /// <summary>Jump or call to a label of this code (rel32).</summary>
        public GameAsm J(string op, string label)
        {
            Hex(op);
            _fix.Add(new KeyValuePair<int, string>(_c.Count, label));
            U32(0);
            return this;
        }

        public GameAsm L(string label)
        {
            if (_labels.ContainsKey(label)) throw new InvalidOperationException("label twice: " + label);
            _labels[label] = _c.Count;
            return this;
        }

        /// <summary>Absolute address of a label (valid after it was set).</summary>
        public uint AddressOf(string label) { return _base + (uint)_labels[label]; }

        public byte[] Done()
        {
            byte[] r = _c.ToArray();
            foreach (KeyValuePair<int, string> f in _fix)
            {
                int at;
                if (!_labels.TryGetValue(f.Value, out at)) throw new InvalidOperationException("unknown label: " + f.Value);
                int d = at - f.Key - 4;
                r[f.Key] = (byte)d; r[f.Key + 1] = (byte)(d >> 8); r[f.Key + 2] = (byte)(d >> 16); r[f.Key + 3] = (byte)(d >> 24);
            }
            return r;
        }

        void U32(uint v) { _c.Add((byte)v); _c.Add((byte)(v >> 8)); _c.Add((byte)(v >> 16)); _c.Add((byte)(v >> 24)); }

        void Hex(string hex)
        {
            int hi = -1;
            for (int i = 0; i < hex.Length; i++)
            {
                char ch = hex[i];
                if (ch == ' ') continue;
                int d = ch >= '0' && ch <= '9' ? ch - '0' : ch >= 'a' && ch <= 'f' ? ch - 'a' + 10 : ch >= 'A' && ch <= 'F' ? ch - 'A' + 10 : -1;
                if (d < 0) throw new ArgumentException("bad hex: " + hex);
                if (hi < 0) hi = d; else { _c.Add((byte)(hi * 16 + d)); hi = -1; }
            }
            if (hi >= 0) throw new ArgumentException("odd hex: " + hex);
        }
    }
}
