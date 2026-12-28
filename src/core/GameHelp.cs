// GameHelp.cs : which help is offered when the game does not open or comes up slowly. No windows, no files: tests/core checks it.
using System;

namespace DeCheLan
{
    public static class GameHelp
    {
        public const int Times = 2;                     // so often it has to happen before anything is offered: one failure may be gone the next time

        public static bool IsDdraw(string error)
        { return error != null && (error.IndexOf("DirectDraw", StringComparison.OrdinalIgnoreCase) >= 0 || error.IndexOf("graphics system", StringComparison.OrdinalIgnoreCase) >= 0); }

        public static bool Said(string said, string key) { return Array.IndexOf((said ?? "").Split(','), key) >= 0; }
        public static string Say(string said, string key) { return Said(said, key) ? said : string.IsNullOrEmpty(said) ? key : said + "," + key; }

        /// <summary>null, "borderless", "xarena" or "cnc". Each is asked once per PC. Slowness has many causes, so it never leads to a download.</summary>
        public static string Next(int ddrawFails, int slow, bool hasCnc, bool xarena, DisplayMode display, string said)
        {
            if (ddrawFails >= Times && !hasCnc)
            {
                string k = xarena ? "xarena" : "cnc";
                if (!Said(said, k)) return k;
            }
            if (slow >= Times)
            {
                if (display == DisplayMode.Full && !Said(said, "borderless")) return "borderless";
                if (!hasCnc && xarena && !Said(said, "xarena")) return "xarena";
            }
            return null;
        }

        public static HelpAsk Question(string key)
        {
            if (key == "borderless") return new HelpAsk { Key = key, Title = "Đổi sang chế độ không viền?", Yes = "Đổi", No = "Để sau",
                Text = "Game trên máy này mất hơn 10 giây mới hiện lên. Chế độ không viền vẫn phủ kín màn hình nhưng Windows không phải đổi chế độ màn hình, nên thường lên nhanh hơn. Đổi lại lúc nào cũng được trong Cài đặt." };
            if (key == "xarena") return new HelpAsk { Key = key, Title = "Dùng thư mục game của XArena?", Yes = "Dùng", No = "Để sau",
                Text = "Máy này mở game không ổn bằng DirectDraw của Windows. Bản game của XArena trên máy bạn có sẵn cnc-ddraw, phần vẽ hình thay cho DirectDraw. HLTPlay chỉ mở game từ thư mục đó, không sửa gì trong đó. Đổi lại lúc nào cũng được trong Cài đặt." };
            return new HelpAsk { Key = key, Title = "Cài cnc-ddraw để mở được game?", Yes = "Cài", No = "Để sau",
                Text = "DirectDraw của Windows không mở được game trên máy này. cnc-ddraw 7.1.0.0 là phần mềm miễn phí của FunkyFr3sh (giấy phép MIT), vẽ hình thay cho DirectDraw.\n\n"
                     + "HLTPlay sẽ tải 2,7 MB từ github.com/FunkyFr3sh/cnc-ddraw, chỉ nhận đúng file tác giả đã phát hành, rồi cất vào %LOCALAPPDATA%\\DeCheLAN\\ddraw. HLTPlay không tự kiểm được mã bên trong file. Ngày 28/12/2026 có 1 trên 70 phần mềm diệt virus (VBA32) nghi ngờ file này, Microsoft thì không.\n\n"
                     + "Chỉ game do HLTPlay mở mới dùng nó. Thư mục game và Windows giữ nguyên. Muốn gỡ thì vào Cài đặt." };
        }
    }
}
