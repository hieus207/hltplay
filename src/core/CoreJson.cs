// CoreJson.cs : a small JSON writer and reader for the headless mode and for the bodies of room messages.
// Works on the public fields and properties of the contract types. No library needed.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace DeCheLan
{
    public static class CoreJson
    {
        // ------------------------------------------------------------------ write
        public static string Write(object value)
        {
            StringBuilder sb = new StringBuilder(256);
            WriteValue(sb, value, 0);
            return sb.ToString();
        }

        public static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        // everything outside ASCII is escaped: the line survives any console code page
                        if (c < 32 || c > 126) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        static void WriteValue(StringBuilder sb, object v, int depth)
        {
            if (v == null) { sb.Append("null"); return; }
            if (depth > 24) { sb.Append("null"); return; }
            Type t = v.GetType();
            if (v is string) { WriteString(sb, (string)v); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (t.IsEnum) { WriteString(sb, v.ToString()); return; }
            if (v is int || v is long || v is short || v is byte || v is uint || v is ulong || v is ushort || v is sbyte)
            { sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture)); return; }
            if (v is double || v is float || v is decimal)
            { sb.Append(Convert.ToDouble(v, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture)); return; }
            if (v is DateTime) { WriteString(sb, ((DateTime)v).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)); return; }
            if (v is byte[]) { WriteString(sb, Convert.ToBase64String((byte[])v)); return; }
            IDictionary dict = v as IDictionary;
            if (dict != null)
            {
                sb.Append('{');
                bool firstD = true;
                foreach (DictionaryEntry e in dict)
                {
                    if (!firstD) sb.Append(',');
                    firstD = false;
                    WriteString(sb, Convert.ToString(e.Key, CultureInfo.InvariantCulture));
                    sb.Append(':');
                    WriteValue(sb, e.Value, depth + 1);
                }
                sb.Append('}');
                return;
            }
            IEnumerable list = v as IEnumerable;
            if (list != null)
            {
                sb.Append('[');
                bool firstL = true;
                foreach (object o in list)
                {
                    if (!firstL) sb.Append(',');
                    firstL = false;
                    WriteValue(sb, o, depth + 1);
                }
                sb.Append(']');
                return;
            }
            sb.Append('{');
            bool first = true;
            foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!first) sb.Append(',');
                first = false;
                WriteString(sb, f.Name);
                sb.Append(':');
                WriteValue(sb, f.GetValue(v), depth + 1);
            }
            foreach (PropertyInfo p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!p.CanRead || p.GetIndexParameters().Length != 0) continue;
                object pv;
                try { pv = p.GetValue(v, null); } catch { continue; }
                if (!first) sb.Append(',');
                first = false;
                WriteString(sb, p.Name);
                sb.Append(':');
                WriteValue(sb, pv, depth + 1);
            }
            sb.Append('}');
        }

        // ------------------------------------------------------------------ read
        /// <summary>Parses into Dictionary&lt;string,object&gt;, List&lt;object&gt;, string, double, bool, null. Throws FormatException.</summary>
        public static object Parse(string text)
        {
            if (text == null) throw new FormatException("JSON rỗng");
            int pos = 0;
            object v = ReadValue(text, ref pos, 0);
            SkipWs(text, ref pos);
            if (pos != text.Length) throw new FormatException("JSON thừa ký tự ở vị trí " + pos);
            return v;
        }

        /// <summary>Parses and fills an object of the given type; null when the text is not valid for it.</summary>
        public static T Read<T>(string text) where T : class
        {
            try { return (T)Bind(typeof(T), Parse(text)); }
            catch { return null; }
        }

        static void SkipWs(string s, ref int p)
        {
            while (p < s.Length && (s[p] == ' ' || s[p] == '\t' || s[p] == '\r' || s[p] == '\n')) p++;
        }

        static object ReadValue(string s, ref int p, int depth)
        {
            if (depth > 64) throw new FormatException("JSON lồng quá sâu");
            SkipWs(s, ref p);
            if (p >= s.Length) throw new FormatException("JSON bị cụt");
            char c = s[p];
            if (c == '{')
            {
                p++;
                Dictionary<string, object> d = new Dictionary<string, object>();
                SkipWs(s, ref p);
                if (p < s.Length && s[p] == '}') { p++; return d; }
                while (true)
                {
                    SkipWs(s, ref p);
                    if (p >= s.Length || s[p] != '"') throw new FormatException("JSON thiếu tên ở vị trí " + p);
                    string key = ReadString(s, ref p);
                    SkipWs(s, ref p);
                    if (p >= s.Length || s[p] != ':') throw new FormatException("JSON thiếu dấu : ở vị trí " + p);
                    p++;
                    d[key] = ReadValue(s, ref p, depth + 1);
                    SkipWs(s, ref p);
                    if (p < s.Length && s[p] == ',') { p++; continue; }
                    if (p < s.Length && s[p] == '}') { p++; return d; }
                    throw new FormatException("JSON sai ở vị trí " + p);
                }
            }
            if (c == '[')
            {
                p++;
                List<object> l = new List<object>();
                SkipWs(s, ref p);
                if (p < s.Length && s[p] == ']') { p++; return l; }
                while (true)
                {
                    l.Add(ReadValue(s, ref p, depth + 1));
                    SkipWs(s, ref p);
                    if (p < s.Length && s[p] == ',') { p++; continue; }
                    if (p < s.Length && s[p] == ']') { p++; return l; }
                    throw new FormatException("JSON sai ở vị trí " + p);
                }
            }
            if (c == '"') return ReadString(s, ref p);
            if (string.CompareOrdinal(s, p, "true", 0, 4) == 0) { p += 4; return true; }
            if (string.CompareOrdinal(s, p, "false", 0, 5) == 0) { p += 5; return false; }
            if (string.CompareOrdinal(s, p, "null", 0, 4) == 0) { p += 4; return null; }
            int start = p;
            while (p < s.Length && (char.IsDigit(s[p]) || s[p] == '-' || s[p] == '+' || s[p] == '.' || s[p] == 'e' || s[p] == 'E')) p++;
            if (p == start) throw new FormatException("JSON sai ở vị trí " + p);
            double num;
            if (!double.TryParse(s.Substring(start, p - start), NumberStyles.Float, CultureInfo.InvariantCulture, out num))
                throw new FormatException("JSON có số sai ở vị trí " + start);
            return num;
        }

        static string ReadString(string s, ref int p)
        {
            p++;                                        // opening quote
            StringBuilder sb = new StringBuilder();
            while (true)
            {
                if (p >= s.Length) throw new FormatException("JSON có chuỗi bị cụt");
                char c = s[p++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (p >= s.Length) throw new FormatException("JSON có chuỗi bị cụt");
                char e = s[p++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (p + 4 > s.Length) throw new FormatException("JSON có chuỗi bị cụt");
                        sb.Append((char)int.Parse(s.Substring(p, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        p += 4;
                        break;
                    default: sb.Append(e); break;
                }
            }
        }

        // ------------------------------------------------------------------ bind to contract types
        public static object Bind(Type t, object v)
        {
            if (v == null) return t.IsValueType ? Activator.CreateInstance(t) : null;
            if (t == typeof(string)) return v as string ?? Convert.ToString(v, CultureInfo.InvariantCulture);
            if (t == typeof(bool)) return v is bool ? (bool)v : false;
            if (t == typeof(int)) return (int)ToDouble(v);
            if (t == typeof(long)) return (long)ToDouble(v);
            if (t == typeof(short)) return (short)ToDouble(v);
            if (t == typeof(double)) return ToDouble(v);
            if (t == typeof(float)) return (float)ToDouble(v);
            if (t.IsEnum)
            {
                string name = v as string;
                if (name != null) { try { return Enum.Parse(t, name, true); } catch { return Activator.CreateInstance(t); } }
                return Enum.ToObject(t, (int)ToDouble(v));
            }
            if (t == typeof(DateTime))
            {
                DateTime dt;
                if (v is string && DateTime.TryParse((string)v, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out dt)) return dt;
                return new DateTime(0, DateTimeKind.Utc);
            }
            if (t == typeof(byte[])) return v is string ? Convert.FromBase64String((string)v) : null;
            if (t == typeof(object)) return v;
            List<object> list = v as List<object>;
            if (t.IsArray)
            {
                if (list == null) return null;
                Type et = t.GetElementType();
                Array arr = Array.CreateInstance(et, list.Count);
                for (int i = 0; i < list.Count; i++) arr.SetValue(Bind(et, list[i]), i);
                return arr;
            }
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>))
            {
                IList target = (IList)Activator.CreateInstance(t);
                if (list == null) return target;
                Type et = t.GetGenericArguments()[0];
                for (int i = 0; i < list.Count; i++) target.Add(Bind(et, list[i]));
                return target;
            }
            Dictionary<string, object> d = v as Dictionary<string, object>;
            if (d == null) return null;
            object o = Activator.CreateInstance(t);
            foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                object fv;
                if (!d.TryGetValue(f.Name, out fv)) continue;
                object bound = Bind(f.FieldType, fv);
                if (bound == null && f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(List<>)) continue;   // keep the empty list of the constructor
                f.SetValue(o, bound);
            }
            return o;
        }

        static double ToDouble(object v)
        {
            if (v is double) return (double)v;
            if (v is bool) return (bool)v ? 1 : 0;
            double d;
            if (v is string && double.TryParse((string)v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            return 0;
        }
    }
}
