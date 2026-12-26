// VlanUi.cs : the words for the states of the group (the virtual LAN that comes with the client),
// shared by the card on the home page and the line in the check list.
using System;
using System.Globalization;

namespace DeCheLan
{
    internal static class VlanUi
    {
        /// <summary>One or two words for the state; key = colour (Ok, Warn, Bad, Ink3).</summary>
        public static string StateWord(VlanState v, out string key, out bool spin)
        {
            spin = false;
            switch (v.Phase)
            {
                case VlanPhase.Ready: key = "Ok"; return "Đã nối";
                case VlanPhase.Connecting: key = "Warn"; spin = true; return v.Leaves ? "Đang chuyển nhóm…" : "Đang nối…";
                case VlanPhase.Installing: key = "Warn"; spin = true; return "Đang cài…";
                case VlanPhase.NoGroup: key = "Warn"; return "Chưa vào nhóm";
                case VlanPhase.NotInstalled: key = "Ink3"; return "Chưa cài";
                case VlanPhase.ServiceDown: key = "Bad"; return "Chưa chạy";
                case VlanPhase.Failed: key = "Bad"; return "Không nối được";
                default: key = "Ink3"; spin = true; return "Đang kiểm tra…";
            }
        }

        /// <summary>What happens and what to do; null = nothing to say.</summary>
        public static string Hint(VlanState v)
        {
            switch (v.Phase)
            {
                case VlanPhase.Ready:
                    return v.Peers == null || v.Peers.Count == 0 ? "Gửi mã này cho anh em. Mỗi người nhập một lần là thấy phòng của nhau." : null;
                case VlanPhase.Connecting:
                    return "Đang nối vào nhóm. Trong lúc chờ bạn vẫn tạo phòng được.";
                case VlanPhase.Installing:
                    return "Đang cài, khoảng một phút. Windows hỏi quyền quản trị thì bấm «Yes».";
                case VlanPhase.NoGroup:
                    return "Người đầu tiên tạo nhóm mới rồi gửi mã cho anh em. Ai đã có mã thì nhập mã.";
                case VlanPhase.NotInstalled:
                    return "Cài một lần để anh em ở nhà khác thấy phòng của nhau. Client tải ZeroTier One 1.16.2 (của ZeroTier, Inc.) rồi thêm một dịch vụ và một card mạng ảo. Windows sẽ hỏi quyền quản trị, bấm «Yes».";
                case VlanPhase.ServiceDown:
                    return !string.IsNullOrEmpty(v.Error) ? v.Error : "Mạng của nhóm đã cài nhưng chưa chạy. Bấm «Thử lại»; nếu vẫn vậy hãy khởi động lại máy.";
                case VlanPhase.Failed:
                    return !string.IsNullOrEmpty(v.Error) ? v.Error : "Không nối được vào nhóm. Kiểm tra mạng Internet rồi bấm «Thử lại».";
                default:
                    return string.IsNullOrEmpty(v.GroupCode) ? "Đang kiểm tra máy này đã cài phần mạng của nhóm (ZeroTier) chưa, thường mất vài giây."
                        : "Đang mở lại nhóm " + v.GroupCode + " bạn đã vào lần trước, thường mất vài giây.";
            }
        }

        /// <summary>The steps of getting into a group: which one of how many, in words.</summary>
        public static string StepText(VlanState v, out int now, out int all)
        {
            all = v.Leaves ? 4 : 3; now = (int)v.Step - (v.Leaves ? 0 : 1); now = Math.Max(1, Math.Min(all, now));
            string t = v.Step == VlanStep.Leave ? "rời nhóm cũ" : v.Step == VlanStep.Windows ? "Windows tự thiết lập, không cần bấm gì" : v.Step == VlanStep.Announce ? "báo địa chỉ cho máy bạn bè" : "tạo card mạng";
            return "Bước " + now + "/" + all + ": " + t;
        }

        /// <summary>"Đã 35 giây, lần trước mất 1 phút 37 giây"</summary>
        public static string TimeText(VlanState v, DateTime utc)
        {
            int s = v.SinceUtc.Ticks == 0 ? 0 : (int)Math.Max(0, (utc - v.SinceUtc).TotalSeconds);
            if (v.UsualMs > 0 && s <= v.UsualMs / 1000 + 5) return "Đã " + Span(s) + ", lần trước trên máy này mất " + Span((v.UsualMs + 500) / 1000) + ".";
            return s < 60 ? "Đã " + Span(s) + ", thường từ 10 giây tới hơn 1 phút." : "Đã " + Span(s) + ", Windows trên máy này hơi chậm, chờ thêm chút.";
        }
        static string Span(int s) { return s < 60 ? s + " giây" : s % 60 == 0 ? (s / 60) + " phút" : (s / 60) + " phút " + (s % 60) + " giây"; }

        /// <summary>"Thấy 3 máy bạn · 2 nối thẳng, 1 đi vòng"</summary>
        public static string PeersText(VlanState v)
        {
            int n = v.Peers != null ? v.Peers.Count : 0, relay = 0;
            if (n == 0) return "Chưa thấy máy bạn nào trong nhóm";
            foreach (VlanPeer p in v.Peers) if (!p.Direct) relay++;
            string t = "Thấy " + n.ToString(CultureInfo.InvariantCulture) + " máy bạn";
            if (relay == 0) return t + "  ·  nối thẳng";
            if (relay == n) return t + "  ·  đang đi vòng, hơi trễ";
            return t + "  ·  " + (n - relay) + " nối thẳng, " + relay + " đi vòng";
        }

        /// <summary>The same as one line of the check list.</summary>
        public static CheckLevel Level(VlanState v)
        {
            if (v.Phase == VlanPhase.Ready) return CheckLevel.Ok;
            if (v.Phase == VlanPhase.ServiceDown || v.Phase == VlanPhase.Failed) return CheckLevel.Bad;
            return CheckLevel.Warn;
        }

        public static string LineTitle(VlanState v)
        {
            string key; bool spin;
            string w = StateWord(v, out key, out spin);
            string t = "Nhóm: " + w.ToLowerInvariant();
            if (!string.IsNullOrEmpty(v.GroupCode) && (v.Phase == VlanPhase.Ready || v.Phase == VlanPhase.Connecting)) t += "  ·  mã " + v.GroupCode;
            return t;
        }

        public static string LineDetail(VlanState v)
        {
            if (v.Phase == VlanPhase.Ready)
                return "Địa chỉ của bạn " + v.Ip + ". " + PeersText(v) + ".";
            return Hint(v);
        }
    }
}
