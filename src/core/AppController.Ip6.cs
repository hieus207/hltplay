// AppController.Ip6.cs : IPv6 of the card of this home (vlan/Ip6.cs). With IPv6 on both sides two PCs may get a direct way although their routers allow none over IPv4.
// The player chooses once: on for good, on only while the program runs, or never. Nothing is switched while a game is open; the detour over a friend stays the first help.
using System;
using System.Collections.Generic;

namespace HLTPlay
{
    public sealed partial class AppController
    {
        public const int Ip6LookMs = 5000;              // how often the card is looked at
        public const int Ip6NoneMs = 30000;             // switched on by us and no address of the Internet after so long: this router hands out none
        public const int Ip6AgainMs = 60000;            // an order that did not work is not repeated before this
        public const int Ip6NoneDays = 7;               // a router without IPv6 is tried again after so many days

        Ip6State _ip6 = new Ip6State(); DateTime _ip6At = DateTime.MinValue, _ip6TryAt = DateTime.MinValue, _ip6Since = DateTime.MinValue;
        bool _ip6Busy, _ip6Later, _ip6Install; string _ip6Ask, _ip6Note; bool _ip6Fixed;

        void Ip6Step(DateTime now)
        {
            if (_path == null) return;
            if ((now - _ip6At).TotalMilliseconds >= Ip6LookMs)
            {
                _ip6At = now; Ip6State s = _path.Ip6Look() ?? new Ip6State();
                if (s.ToString() != _ip6.ToString()) { _log.Write("ip6: " + s); _dirty = true; }
                _ip6 = s;
            }
            Ip6State st = _ip6; int mode = _set.Ip6Mode < 1 || _set.Ip6Mode > 3 ? 0 : _set.Ip6Mode; bool none = Ip6NoneHere(st, now), ours = _set.Ip6Ours && st.Bound;
            if (!ours || st.Global) _ip6Since = DateTime.MinValue; else if (_ip6Since == DateTime.MinValue) _ip6Since = now;

            if (!_ip6Busy && !_pathBusy && !GameBusy && st.Card != null && !st.Policy && (now - _ip6TryAt).TotalMilliseconds >= Ip6AgainMs)
            {
                if (ours && !st.Global && (now - _ip6Since).TotalMilliseconds >= Ip6NoneMs)
                {
                    _set.Ip6None = st.Gate + "|" + now.ToString("yyyy-MM-dd"); SaveSettings(); _log.Write("ip6: no address after " + Ip6NoneMs / 1000 + " s, this router hands out none");
                    Tell("Modem nhà này không cấp IPv6, HLTPlay đã trả lại như cũ.", CheckLevel.Warn);
                    if (_path.Ip6Ready) Ip6Switch(false, now);
                }
                else if ((mode == 1 || mode == 2) && !st.Bound && !none)
                {
                    if (_path.Ip6Ready) Ip6Switch(true, now);
                    else if (_ip6Install) { _ip6Install = false; _log.Write("ip6: the service has to be installed or updated first"); InstallPath(null); }      // the choice was made just now: Windows asks once
                }
                else if (mode == 3 && _set.Ip6Ours && _path.Ip6Ready) Ip6Switch(false, now);
            }

            // the question: only when it could help this PC, in the waiting room, once per start of the program
            bool due = mode == 0 && !_ip6Later && st.Card != null && !st.Bound && !st.Policy && !GameBusy && _room != null && _room.Phase == RoomPhase.Waiting;
            string ask = due ? _ip6Ask : null;
            if (due && ask == null)
            {
                List<string> names = new List<string>();
                foreach (Member m in _room.Members)
                {
                    LinkReport.LinkLine l; string id = LinkRules.Short(m.Id);
                    if (id != null && m.Online && _linkReport.Lines.TryGetValue(id, out l) && (l.Way == 'r' || l.Way == 'v')) names.Add(CoreUtil.Name(m));
                }
                if (names.Count > 0) ask = string.Join(", ", names.ToArray());
            }
            if (ask != _ip6Ask) { _ip6Ask = ask; _dirty = true; if (ask != null) _log.Write("ip6: question, no direct way to " + ask); }

            bool six = _vlan != null && _vlan.Net != null && _vlan.Net.IndexOf('6') >= 0, fix = st.Policy || (st.Bound && !_set.Ip6Ours);
            string note = st.Card == null ? null
                : st.Policy ? "IPv6 đang bị tắt cho cả máy trong Windows, HLTPlay không bật được."
                : _ip6Busy ? "Đang đổi IPv6 của card mạng..."
                : st.Bound && !_set.Ip6Ours ? (st.Global ? "Máy này đã bật IPv6 sẵn, không cần làm gì." : "Máy này đã bật IPv6 sẵn, nhưng modem nhà này không cấp địa chỉ IPv6.")
                : none ? "Modem nhà này không cấp IPv6, nên HLTPlay để tắt ở mạng này."
                : st.Bound ? (!st.Global ? "Đã bật, đang chờ modem cấp địa chỉ IPv6..." : six ? "IPv6 đang bật và dùng được." : "IPv6 đã bật. Mạng nhóm cần 1 đến 2 phút mới dùng được nó.")
                : (mode == 1 || mode == 2) && !_path.Ip6Ready ? "Chưa bật được: cần bấm Yes khi Windows hỏi. Chọn lại để thử lần nữa."
                : null;
            if (note != _ip6Note || fix != _ip6Fixed) { _ip6Note = note; _ip6Fixed = fix; _dirty = true; }
        }

        /// <summary>o = off in Windows and we could switch it on, x = on but no address of the Internet; "" = fine or nothing to say. Goes out with the other signs of this network.</summary>
        string Ip6Sign()
        {
            Ip6State st = _ip6; if (st.Card == null) return "";
            return !st.Bound ? (st.Policy ? "x" : "o") : st.Global ? "" : "x";
        }

        static bool Ip6NoneHere(Ip6State st, DateTime now, string none)
        {
            if (string.IsNullOrEmpty(none) || st.Gate == null || !none.StartsWith(st.Gate + "|", StringComparison.Ordinal)) return false;
            DateTime day; return DateTime.TryParseExact(none.Substring(st.Gate.Length + 1), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out day)
                && (now - day).TotalDays < Ip6NoneDays && (now - day).TotalDays > -2;
        }
        bool Ip6NoneHere(Ip6State st, DateTime now) { return Ip6NoneHere(st, now, _set.Ip6None); }

        void Ip6Switch(bool on, DateTime now)
        {
            _ip6Busy = true; _ip6TryAt = now; _dirty = true; string why = null;
            _log.Write("ip6: asking the service to switch it " + (on ? "on" : "off"));
            Background("ip6 " + (on ? "on" : "off"), delegate { why = _path.Ip6(on); }, delegate
            {
                _ip6Busy = false; _ip6At = DateTime.MinValue; _dirty = true; _log.Write("ip6: " + (on ? "on" : "off") + " -> " + (why ?? "done"));
                if (why != null) return;
                _set.Ip6Ours = on; SaveSettings(); _ip6TryAt = DateTime.MinValue;
            });
        }

        /// <summary>The answer to the question, or the choice on the settings page. 0 = not now: the question comes again after the next start.</summary>
        public void SetIp6(int mode)
        {
            Post(delegate
            {
                _ip6Ask = null; _dirty = true;
                if (mode < 1 || mode > 3) { _ip6Later = true; _log.Write("ip6: not now"); return; }
                _log.Write("ip6: chosen " + mode + " (1 on, 2 while the program runs, 3 never)");
                _set.Ip6Mode = mode; if (mode != 3) _set.Ip6None = null;        // asked for by the player: also a router that gave none is tried once more
                SaveSettings(); _ip6Install = mode != 3; _ip6TryAt = DateTime.MinValue; _linkAt = DateTime.MinValue;
            });
        }

        /// <summary>The program ends: "only while it runs" takes its switch back, unless a game still needs the way.</summary>
        void EndIp6()
        {
            if (_path == null || _set.Ip6Mode != 2 || !_set.Ip6Ours || GameBusy || !_path.Ip6Ready) return;
            try { string why = _path.Ip6(false); _log.Write("end: ip6 off -> " + (why ?? "done")); if (why == null) { _set.Ip6Ours = false; SaveSettings(); } }
            catch (Exception e) { _log.Write("end: ip6 " + e.Message); }
        }
    }
}
