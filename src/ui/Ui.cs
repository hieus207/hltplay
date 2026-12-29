// Ui.cs : small helpers of the window: embedded resources, theme, texts, log.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace DeCheLan
{
    internal static class Ui
    {
        // ------------------------------------------------------------------ log
        static readonly object LogLock = new object();

        public static void Log(string text)
        {
            try
            {
                Action<string> sink = UiHost.LogSink;
                if (sink != null) { sink("ui: " + text); return; }
                string file = UiHost.LogFile;
                if (string.IsNullOrEmpty(file)) return;
                lock (LogLock)
                {
                    File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " ui: " + text + "\r\n", Encoding.UTF8);
                }
            }
            catch { }
        }

        // ------------------------------------------------------------------ embedded resources
        public static Stream OpenResource(string fileName)
        {
            Assembly asm = typeof(Ui).Assembly;
            Stream s = asm.GetManifestResourceStream(fileName);
            if (s != null) return s;
            foreach (string n in asm.GetManifestResourceNames())
            {
                if (n.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase) || n.EndsWith("\\" + fileName, StringComparison.OrdinalIgnoreCase) || n.EndsWith("/" + fileName, StringComparison.OrdinalIgnoreCase))
                    return asm.GetManifestResourceStream(n);
            }
            throw new InvalidOperationException("Thiếu tài nguyên giao diện \"" + fileName + "\" trong file chạy. Hãy tải lại bản HLTPlay đầy đủ.");
        }

        public static object LoadXaml(string fileName)
        {
            using (Stream s = OpenResource(fileName))
            {
                try { using (StreamReader r = new StreamReader(s, Encoding.UTF8)) return XamlReader.Parse(Festive.Paint(Lang.Xaml(r.ReadToEnd()))); }
                catch (Exception e)
                {
                    Log("XAML " + fileName + ": " + e.Message);
                    throw new InvalidOperationException("Không dựng được giao diện (" + fileName + "): " + e.Message, e);
                }
            }
        }

        [ThreadStatic] static ResourceDictionary _theme;

        /// <summary>The theme of the calling thread (brushes belong to the thread that made them).</summary>
        public static ResourceDictionary Theme
        {
            get
            {
                if (_theme == null) _theme = (ResourceDictionary)LoadXaml("Theme.xaml");
                return _theme;
            }
        }

        /// <summary>The colours change (Festive.On): what is built from now on reads the theme again.</summary>
        public static void NewTheme() { _theme = null; }

        public static Brush B(string key) { return (Brush)Theme[key]; }
        public static Geometry G(string key) { return (Geometry)Theme[key]; }
        public static Style S(string key) { return (Style)Theme[key]; }

        public static T Find<T>(FrameworkElement root, string name) where T : class
        {
            T found = root.FindName(name) as T;
            if (found == null) throw new InvalidOperationException("Giao diện thiếu phần \"" + name + "\".");
            return found;
        }

        public static void Show(UIElement e, bool visible)
        {
            Visibility v = visible ? Visibility.Visible : Visibility.Collapsed;
            if (e.Visibility != v) e.Visibility = v;
        }

        public static void SetText(TextBlock t, string text)
        {
            text = text == null ? "" : Lang.T(text);
            if (t.Text != text) t.Text = text;
        }

        /// <summary>A name or a code: never translated.</summary>
        public static void SetRaw(TextBlock t, string text)
        {
            if (text == null) text = "";
            if (t.Text != text) t.Text = text;
        }

        /// <summary>Text of a box follows the state only while nobody is typing in it.</summary>
        public static void SyncBox(TextBox box, string value)
        {
            if (value == null) value = "";
            if (box.IsKeyboardFocusWithin) return;
            if (box.Text != value) box.Text = value;
        }

        public static Path Icon(string key, double size, Brush fill)
        {
            Path p = new Path();
            p.Data = G(key);
            p.Width = size; p.Height = size;
            p.Stretch = Stretch.Uniform;
            p.VerticalAlignment = VerticalAlignment.Center;
            if (fill != null) p.Fill = fill;
            else p.Style = S("Ico");
            return p;
        }

        // ------------------------------------------------------------------ texts
        public static string Clock(int ms)
        {
            if (ms < 0) ms = 0;
            int s = ms / 1000;
            int h = s / 3600, m = (s / 60) % 60, sec = s % 60;
            if (h > 0) return h.ToString(CultureInfo.InvariantCulture) + ":" + m.ToString("00", CultureInfo.InvariantCulture) + ":" + sec.ToString("00", CultureInfo.InvariantCulture);
            return m.ToString(CultureInfo.InvariantCulture) + ":" + sec.ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>"35 giây", "2 phút 10 giây"</summary>
        public static string Span(int ms)
        {
            if (ms < 0) ms = 0;
            int s = (ms + 500) / 1000;
            if (s < 60) return s.ToString(CultureInfo.InvariantCulture) + " giây";
            int m = s / 60; s = s % 60;
            if (s == 0) return m.ToString(CultureInfo.InvariantCulture) + " phút";
            return m.ToString(CultureInfo.InvariantCulture) + " phút " + s.ToString(CultureInfo.InvariantCulture) + " giây";
        }

        /// <summary>"22:41 hôm nay", "22:41 hôm qua", "22:41 ngày 20/12"</summary>
        public static string When(DateTime utc, DateTime nowLocal)
        {
            if (utc.Year < 2000) return "không rõ lúc nào";
            DateTime t = utc.Kind == DateTimeKind.Local ? utc : DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
            string hm = t.ToString("HH:mm", CultureInfo.InvariantCulture);
            int days = (int)(nowLocal.Date - t.Date).TotalDays;
            if (days == 0) return hm + " hôm nay";
            if (days == 1) return hm + " hôm qua";
            return hm + " ngày " + t.ToString("d/M", CultureInfo.InvariantCulture);
        }

        public static string KindText(GameKind k)
        {
            if (k == GameKind.HD) return "HD";
            if (k == GameKind.R2R) return "R2R";
            return "?";
        }

        public static string PersonText(Person p)
        {
            switch (p.State)
            {
                case PersonState.Free: return "đang rảnh";
                case PersonState.InRoom: return string.IsNullOrEmpty(p.RoomName) ? "đang ở trong phòng" : "ở «" + p.RoomName + "»";
                case PersonState.Playing: return "đang chơi";
                default: return "đang bận";
            }
        }

        public static string GroupName(string g)
        {
            if (string.IsNullOrEmpty(g)) return "chưa rõ";
            if (g == "n") return "Bản gốc";
            if (g == "a") return "GPlay (a)";
            if (g == "r") return "Choson (r)";
            if (g.StartsWith("x:")) return "Lạ " + g.Substring(2);
            return g;
        }

        public static string PhaseText(RoomPhase p)
        {
            switch (p)
            {
                case RoomPhase.Waiting: return "Đang chờ";
                case RoomPhase.Preparing: return "Đang vào trận";
                case RoomPhase.Playing: return "Đang chơi";
                default: return "Bị gián đoạn";
            }
        }

        public static string GameText(MemberStatus st)
        {
            if (st == null) return "";
            if (!string.IsNullOrEmpty(st.Error) && (st.Game == GamePhase.Failed || st.Game == GamePhase.Crashed)) return st.Error;
            if (!string.IsNullOrEmpty(st.Step) && st.Game != GamePhase.Playing && st.Game != GamePhase.Paused) return st.Step;
            return GameText(st.Game);
        }

        public static string GameText(GamePhase g)
        {
            switch (g)
            {
                case GamePhase.None: return "Chưa mở game";
                case GamePhase.Starting: return "Đang mở game…";
                case GamePhase.Menu: return "Đang qua menu…";
                case GamePhase.WaitingTurn: return "Chờ đến lượt vào";
                case GamePhase.Joining: return "Đang vào phòng trong game…";
                case GamePhase.InLobby: return "Đã vào sảnh trong game";
                case GamePhase.Loading: return "Đang tải trận…";
                case GamePhase.Playing: return "Đang chơi";
                case GamePhase.Paused: return "Đang tạm dừng";
                case GamePhase.Finished: return "Đã xong trận";
                case GamePhase.Closed: return "Đã đóng game";
                case GamePhase.Crashed: return "Game bị thoát";
                default: return "Không vào được trận";
            }
        }

        public static string[] ColorNames = { "", "xanh dương", "đỏ", "vàng", "nâu", "cam", "xanh lá", "xám", "xanh ngọc" };

        public static Brush PlayerBrush(int number)
        {
            if (number < 1 || number > 8) return B("Line2");
            return B("P" + number.ToString(CultureInfo.InvariantCulture));
        }

        public static string Names(List<SavePlayer> players, int max)
        {
            if (players == null || players.Count == 0) return "";
            StringBuilder sb = new StringBuilder();
            int n = 0;
            foreach (SavePlayer p in players)
            {
                if (string.IsNullOrEmpty(p.Nickname)) continue;
                if (n == max) { sb.Append(" và " + (players.Count - max).ToString(CultureInfo.InvariantCulture) + " người nữa"); break; }
                if (n > 0) sb.Append(", ");
                sb.Append(p.Nickname);
                n++;
            }
            return sb.ToString();
        }

        /// <summary>Long paths keep their beginning and their end.</summary>
        public static string ShortPath(string path, int max)
        {
            if (string.IsNullOrEmpty(path) || path.Length <= max) return path ?? "";
            int tail = max * 3 / 5, head = max - tail - 1;
            return path.Substring(0, head) + "…" + path.Substring(path.Length - tail);
        }

        public static Member FindMember(RoomState room, string id)
        {
            if (room == null || id == null) return null;
            foreach (Member m in room.Members) if (m.Id == id) return m;
            return null;
        }
    }
}
