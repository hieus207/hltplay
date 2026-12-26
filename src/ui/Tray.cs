// Tray.cs : the small icon next to the clock. The X of the window only hides it there (unless the player chose otherwise on the setup page):
// the client stays in its group and in its room, and the next opening takes no time.
using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using WF = System.Windows.Forms;

namespace DeCheLan
{
    internal sealed class Tray : IDisposable
    {
        readonly WF.NotifyIcon _icon; readonly Action _open, _quit;

        public Tray(Action open, Action quit)
        {
            _open = open; _quit = quit;
            _icon = new WF.NotifyIcon { Text = "HLTPlay" }; Menu();
            try { _icon.Icon = Icon.ExtractAssociatedIcon(Assembly.GetEntryAssembly().Location); } catch (Exception) { _icon.Icon = SystemIcons.Application; }
            _icon.MouseClick += delegate(object s, WF.MouseEventArgs e) { if (e.Button == WF.MouseButtons.Left) open(); };
            _icon.BalloonTipClicked += delegate { open(); };
        }

        /// <summary>Also called when the language changes.</summary>
        public void Menu()
        {
            WF.ContextMenu menu = new WF.ContextMenu();
            WF.MenuItem show = new WF.MenuItem(Lang.T("Mở HLTPlay")) { DefaultItem = true }, end = new WF.MenuItem(Lang.T("Thoát hẳn"));
            show.Click += delegate { _open(); }; end.Click += delegate { _quit(); };
            menu.MenuItems.Add(show); menu.MenuItems.Add("-"); menu.MenuItems.Add(end);
            _icon.ContextMenu = menu;
        }

        public bool Visible { get { return _icon.Visible; } set { if (_icon.Visible != value) _icon.Visible = value; } }

        /// <summary>A message of Windows in the corner of the screen; a click opens the window.</summary>
        public void Say(string title, string text) { if (_icon.Visible) _icon.ShowBalloonTip(8000, Lang.T(title), Lang.T(text), WF.ToolTipIcon.None); }

        public void Dispose() { _icon.Visible = false; _icon.Dispose(); }
    }

    /// <summary>The program is started once more while it runs: the second start only calls the window of the first.</summary>
    public static class ShowSignal
    {
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);
        static EventWaitHandle _mine; static RegisteredWaitHandle _wait;      // kept: without a reference the registration ends with the next garbage collection

        public static void Make(string name) { try { _mine = new EventWaitHandle(false, EventResetMode.AutoReset, name); } catch (Exception) { _mine = null; } }

        /// <summary>false = nobody listens (an older version runs).</summary>
        public static bool Call(string name)
        {
            try { using (EventWaitHandle h = EventWaitHandle.OpenExisting(name)) { AllowSetForegroundWindow(-1); return h.Set(); } }
            catch (WaitHandleCannotBeOpenedException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>The window is gone: a new start must not call it any more, it waits for our end instead.</summary>
        public static void End()
        {
            if (_mine == null) return;
            if (_wait != null) _wait.Unregister(null);
            _mine.Close(); _mine = null;
        }

        internal static void Listen(Action called)
        {
            if (_mine != null) _wait = ThreadPool.RegisterWaitForSingleObject(_mine, delegate { called(); }, null, Timeout.Infinite, false);
        }
    }
}
