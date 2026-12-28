// GameNative.cs : Windows calls of the game driver and GameProc, the handle on one game process that this client started.
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace DeCheLan.GameCtl
{
    /// <summary>The game process is gone (ended, crashed or killed).</summary>
    public sealed class GameGoneException : Exception { public GameGoneException() : base("game process is gone") { } }

    /// <summary>The driver cannot go on; Message is a Vietnamese sentence for the player.</summary>
    public sealed class GameFailException : Exception { public GameFailException(string text) : base(text) { } }

    [ComImport, Guid("56FDF342-FD6D-11d0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITaskbarList { void HrInit(); void AddTab(IntPtr h); void DeleteTab(IntPtr h); void ActivateTab(IntPtr h); void SetActiveAlt(IntPtr h); }

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    class TaskbarList { }

    public static class GameNative
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct STARTUPINFO
        {
            public int cb; public string lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }
        [StructLayout(LayoutKind.Sequential)] public struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int pid, tid; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int l, t, r, b; }
        [StructLayout(LayoutKind.Sequential)]
        public struct JOBLIMIT
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags; public UIntPtr MinWs, MaxWs; public uint ActiveProcessLimit;
            public UIntPtr Affinity; public uint PriorityClass, SchedulingClass;
            public ulong io1, io2, io3, io4, io5, io6; public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool SetDllDirectoryW(string dir);
        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool CreateProcessW(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
        [DllImport("kernel32", SetLastError = true)] public static extern IntPtr VirtualAllocEx(IntPtr h, IntPtr a, int size, int type, int protect);
        [DllImport("kernel32", SetLastError = true)] public static extern bool VirtualProtectEx(IntPtr h, IntPtr a, int size, int protect, out int old);
        [DllImport("kernel32", SetLastError = true)] public static extern bool ReadProcessMemory(IntPtr h, IntPtr a, byte[] b, int n, out int read);
        [DllImport("kernel32", SetLastError = true)] public static extern bool WriteProcessMemory(IntPtr h, IntPtr a, byte[] b, int n, out int written);
        [DllImport("kernel32", SetLastError = true)] public static extern IntPtr CreateRemoteThread(IntPtr h, IntPtr sa, int stack, IntPtr start, IntPtr param, int flags, out int id);
        [DllImport("kernel32", CharSet = CharSet.Ansi)] public static extern IntPtr GetModuleHandleA(string name);
        [DllImport("kernel32", CharSet = CharSet.Ansi)] public static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32")] public static extern int WaitForSingleObject(IntPtr h, int ms);
        [DllImport("psapi")] public static extern bool EnumProcessModules(IntPtr h, [Out] IntPtr[] mods, int bytes, out int needed);
        [DllImport("psapi", CharSet = CharSet.Unicode)] public static extern int GetModuleBaseNameW(IntPtr h, IntPtr mod, StringBuilder name, int n);
        [DllImport("psapi", CharSet = CharSet.Unicode)] public static extern int GetModuleFileNameExW(IntPtr h, IntPtr mod, StringBuilder name, int n);
        [DllImport("kernel32")] public static extern bool GetExitCodeThread(IntPtr h, out int code);
        [DllImport("kernel32")] public static extern bool GetExitCodeProcess(IntPtr h, out int code);
        [DllImport("kernel32")] public static extern int ResumeThread(IntPtr h);
        [DllImport("kernel32")] public static extern bool TerminateProcess(IntPtr h, int code);
        [DllImport("kernel32")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32", SetLastError = true)] public static extern IntPtr CreateJobObjectW(IntPtr sa, string name);
        [DllImport("kernel32", SetLastError = true)] public static extern bool SetInformationJobObject(IntPtr job, int cls, ref JOBLIMIT info, int len);
        [DllImport("kernel32", SetLastError = true)] public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        public delegate bool EnumProc(IntPtr hwnd, IntPtr l);
        [DllImport("user32")] public static extern bool EnumWindows(EnumProc e, IntPtr l);
        [DllImport("user32")] public static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32", CharSet = CharSet.Ansi)] public static extern int GetWindowTextA(IntPtr h, StringBuilder s, int n);
        [DllImport("user32", CharSet = CharSet.Ansi)] public static extern int GetClassNameA(IntPtr h, StringBuilder s, int n);
        [DllImport("user32")] public static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32")] public static extern bool PostMessageA(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32", CharSet = CharSet.Ansi)] public static extern IntPtr FindWindowExA(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32", CharSet = CharSet.Ansi)] public static extern IntPtr SendMessageTimeoutA(IntPtr h, int msg, IntPtr w, string l, int flags, int ms, out IntPtr result);
#if !RELEASE
        [DllImport("user32", SetLastError = true, CharSet = CharSet.Unicode)] public static extern IntPtr CreateDesktopW(string name, IntPtr dev, IntPtr mode, int flags, uint access, IntPtr sa);
        [DllImport("user32", SetLastError = true)] public static extern bool SetThreadDesktop(IntPtr h);
        [DllImport("user32")] public static extern bool CloseDesktop(IntPtr h);
#endif
        [DllImport("user32")] public static extern int GetSystemMetrics(int i);
        [DllImport("user32")] public static extern int GetWindowLongA(IntPtr h, int i);
        [DllImport("user32")] public static extern int SetWindowLongA(IntPtr h, int i, int v);
        [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, int flags);
        [DllImport("user32")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] public static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("user32")] public static extern bool IsIconic(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] public struct PLACEMENT { public int length, flags, showCmd, minX, minY, maxX, maxY; public RECT normal; }
        [DllImport("user32")] public static extern bool GetWindowPlacement(IntPtr h, ref PLACEMENT p);
        [DllImport("user32")] public static extern bool AdjustWindowRectEx(ref RECT r, int style, bool menu, int exStyle);
        [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] public static extern bool AllowSetForegroundWindow(int pid);

        public const int WM_CLOSE = 0x10, WM_SETTEXT = 0xC, WM_COMMAND = 0x111, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101;
        public const int WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202;
        public const int VK_TAB = 9, VK_RETURN = 0x0D, VK_ESCAPE = 0x1B, VK_SPACE = 0x20, VK_DOWN = 0x28, VK_F3 = 0x72;

        /// <summary>Unicode environment block: the own environment with changes (value null = remove).</summary>
        public static IntPtr EnvironmentBlock(Dictionary<string, string> changes)
        {
            SortedDictionary<string, string> env = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry e in Environment.GetEnvironmentVariables()) env[(string)e.Key] = (string)e.Value;
            foreach (KeyValuePair<string, string> c in changes) { if (c.Value == null) env.Remove(c.Key); else env[c.Key] = c.Value; }
            StringBuilder b = new StringBuilder();
            foreach (KeyValuePair<string, string> e in env) b.Append(e.Key).Append('=').Append(e.Value).Append('\0');
            b.Append('\0');
            char[] chars = b.ToString().ToCharArray();
            IntPtr p = Marshal.AllocHGlobal(chars.Length * 2);
            Marshal.Copy(chars, 0, p, chars.Length);
            return p;
        }

        public static string TextOf(IntPtr hwnd) { StringBuilder s = new StringBuilder(260); GetWindowTextA(hwnd, s, 260); return s.ToString(); }
        /// <summary>What a message box says (its longest text), one line, at most 160 characters.</summary>
        public static string BoxText(IntPtr dlg)
        {
            string best = ""; IntPtr c = IntPtr.Zero;
            while ((c = FindWindowExA(dlg, c, "Static", null)) != IntPtr.Zero) { string t = TextOf(c).Replace("\r", " ").Replace("\n", " ").Trim(); if (t.Length > best.Length) best = t; }
            return best.Length > 160 ? best.Substring(0, 160) : best;
        }

        public static string ClassOf(IntPtr hwnd) { StringBuilder s = new StringBuilder(260); GetClassNameA(hwnd, s, 260); return s.ToString(); }

        /// <summary>Top-level windows of a process on the desktop of the calling thread.</summary>
        public static List<IntPtr> WindowsOf(int pid)
        {
            List<IntPtr> r = new List<IntPtr>();
            EnumProc cb = delegate(IntPtr w, IntPtr l) { int q; GetWindowThreadProcessId(w, out q); if (q == pid) r.Add(w); return true; };
            EnumWindows(cb, IntPtr.Zero);
            GC.KeepAlive(cb);
            return r;
        }
    }

    /// <summary>One game process started by us: memory, window, keys. Reads throw GameGoneException when the process is gone.</summary>
    public sealed class GameProc : IDisposable
    {
        public IntPtr Handle, Job;
        public int Pid;
        public IntPtr Window;

        public bool Exited { get { return Handle == IntPtr.Zero || GameNative.WaitForSingleObject(Handle, 0) == 0; } }

        public int ExitCode { get { int c; return Handle != IntPtr.Zero && GameNative.GetExitCodeProcess(Handle, out c) ? c : -1; } }

        public byte[] Read(uint a, int n)
        {
            byte[] b = new byte[n]; int r;
            if (!GameNative.ReadProcessMemory(Handle, (IntPtr)(int)a, b, n, out r) || r != n)
            {
                if (Exited) throw new GameGoneException();
                throw new Win32Exception(Marshal.GetLastWin32Error(), "read " + a.ToString("x"));
            }
            return b;
        }

        /// <summary>Like Read, but null instead of an error when the address is not readable (pointers that change while we look).</summary>
        public byte[] TryRead(uint a, int n)
        {
            if (a < 0x10000) return null;
            byte[] b = new byte[n]; int r;
            if (GameNative.ReadProcessMemory(Handle, (IntPtr)(int)a, b, n, out r) && r == n) return b;
            if (Exited) throw new GameGoneException();
            return null;
        }

        public uint U32(uint a) { byte[] b = TryRead(a, 4); return b == null ? 0 : BitConverter.ToUInt32(b, 0); }
        public int I16(uint a) { byte[] b = TryRead(a, 2); return b == null ? 0 : BitConverter.ToInt16(b, 0); }

        public string CStr(uint a, int max)
        {
            byte[] b = TryRead(a, max);
            if (b == null) return null;
            int n = Array.IndexOf(b, (byte)0); if (n < 0) n = max;
            return Encoding.ASCII.GetString(b, 0, n);
        }

        public void Write(uint a, byte[] b)
        {
            int old, w;
            GameNative.VirtualProtectEx(Handle, (IntPtr)(int)a, b.Length, 0x40, out old);
            bool ok = GameNative.WriteProcessMemory(Handle, (IntPtr)(int)a, b, b.Length, out w) && w == b.Length;
            int err = Marshal.GetLastWin32Error();
            GameNative.VirtualProtectEx(Handle, (IntPtr)(int)a, b.Length, old, out old);
            if (!ok) { if (Exited) throw new GameGoneException(); throw new Win32Exception(err, "write " + a.ToString("x")); }
        }

        public void WriteU32(uint a, uint v) { Write(a, BitConverter.GetBytes(v)); }
        public void WriteStr(uint a, string s) { Write(a, Encoding.ASCII.GetBytes(s + "\0")); }

        public uint Alloc(int size)
        {
            IntPtr m = GameNative.VirtualAllocEx(Handle, IntPtr.Zero, size, 0x3000, 0x40);
            if (m == IntPtr.Zero) { if (Exited) throw new GameGoneException(); throw new Win32Exception(Marshal.GetLastWin32Error(), "alloc"); }
            return (uint)(int)m;
        }

        /// <summary>Runs a routine in a new thread of the game and waits. Returns its exit code, or null when it did not end in time.</summary>
        public int? RunThread(uint start, uint param, int limitMs)
        {
            int id, code;
            IntPtr t = GameNative.CreateRemoteThread(Handle, IntPtr.Zero, 0, (IntPtr)(int)start, (IntPtr)(int)param, 0, out id);
            if (t == IntPtr.Zero) { if (Exited) throw new GameGoneException(); throw new Win32Exception(Marshal.GetLastWin32Error(), "thread"); }
            try
            {
                if (GameNative.WaitForSingleObject(t, limitMs) != 0) return null;
                GameNative.GetExitCodeThread(t, out code);
                return code;
            }
            finally { GameNative.CloseHandle(t); }
        }

        // ------------------------------------------------------------ what the game shows
        /// <summary>The box in front of the screen ("Create Dialog", "OKDialog") when there is one, else the screen. For the menus and the lobby.</summary>
        public string TopScreen()
        {
            uint box = U32(GameRules.ScreenMgr + 8), name = box == 0 ? 0 : U32(box + 0x1c);
            string s = name == 0 ? null : CStr(name, 48);
            return string.IsNullOrEmpty(s) ? ScreenName() : s;
        }

        public string ScreenName()
        {
            uint cur = U32(GameRules.ScreenMgr + 0xc);
            if (cur == 0) return null;
            uint name = U32(cur + 0x1c);
            return name == 0 ? null : CStr(name, 48);
        }

        public uint CommPtr { get { return U32(GameRules.Comm); } }
        public uint WorldPtr { get { uint g = U32(GameRules.Game); return g == 0 ? 0 : U32(g + GameRules.WorldOfGame); } }

        /// <summary>Kinds of the session players, index 1..max (index 0 unused). Empty when there is no session.</summary>
        public int[] PlayerKinds()
        {
            uint c = CommPtr;
            if (c == 0) return new int[1];
            int max = I16(c + GameRules.CommMax);
            if (max < 0 || max > 9) max = 0;
            int[] r = new int[max + 1];
            byte[] b = max > 0 ? TryRead(c + GameRules.CommKinds, 4 * (max + 1)) : null;
            if (b != null) for (int i = 1; i <= max; i++) r[i] = BitConverter.ToInt32(b, 4 * i);
            return r;
        }

        // ------------------------------------------------------------ window (on the desktop of the calling thread)
        public IntPtr FindGameWindow()
        {
            foreach (IntPtr w in GameNative.WindowsOf(Pid))
                if (GameNative.ClassOf(w).StartsWith("Age of Empires", StringComparison.Ordinal)) { Window = w; return w; }
            return IntPtr.Zero;
        }

        public IntPtr FindDialog(string title)
        {
            foreach (IntPtr w in GameNative.WindowsOf(Pid))
                if (GameNative.ClassOf(w) == "#32770" && (title == null || GameNative.TextOf(w) == title)) return w;
            return IntPtr.Zero;
        }

        public void Key(int vk)
        {
            GameNative.PostMessageA(Window, GameNative.WM_KEYDOWN, (IntPtr)vk, (IntPtr)1);
            System.Threading.Thread.Sleep(GameRules.KeyHoldMs);
            GameNative.PostMessageA(Window, GameNative.WM_KEYUP, (IntPtr)vk, (IntPtr)1);
        }

        /// <summary>cnc-ddraw eats the first click of a window that does not hold the mouse: an empty spot under the title gets it.</summary>
        public bool ClickEaten;

        /// <summary>Left click at a fraction of the client area.</summary>
        public void Click(double fx, double fy)
        {
            if (ClickEaten) { ClickAt(0.35, 0.07); System.Threading.Thread.Sleep(150); }
            ClickAt(fx, fy);
        }

        void ClickAt(double fx, double fy)
        {
            GameNative.RECT r;
            if (GameNative.IsIconic(Window))                 // a minimised window has no client area: the one it will have again
            {
                GameNative.PLACEMENT pl = new GameNative.PLACEMENT(); pl.length = Marshal.SizeOf(typeof(GameNative.PLACEMENT));
                GameNative.RECT f = new GameNative.RECT();
                if (!GameNative.GetWindowPlacement(Window, ref pl)) return;
                GameNative.AdjustWindowRectEx(ref f, GameNative.GetWindowLongA(Window, -16) & ~0x20000000, false, GameNative.GetWindowLongA(Window, -20));
                r = new GameNative.RECT { r = pl.normal.r - pl.normal.l - (f.r - f.l), b = pl.normal.b - pl.normal.t - (f.b - f.t) };
                if (r.r <= 0 || r.b <= 0) return;
            }
            else if (!GameNative.GetClientRect(Window, out r) || r.r <= 0 || r.b <= 0) return;
            int x = (int)(fx * r.r), y = (int)(fy * r.b);
            IntPtr l = (IntPtr)((y << 16) | (x & 0xffff));
            GameNative.PostMessageA(Window, GameNative.WM_MOUSEMOVE, IntPtr.Zero, l); System.Threading.Thread.Sleep(60);
            GameNative.PostMessageA(Window, GameNative.WM_LBUTTONDOWN, (IntPtr)1, l); System.Threading.Thread.Sleep(80);
            GameNative.PostMessageA(Window, GameNative.WM_LBUTTONUP, IntPtr.Zero, l); System.Threading.Thread.Sleep(60);
        }

        public void Kill()
        {
            if (Handle != IntPtr.Zero && !Exited) { GameNative.TerminateProcess(Handle, 1); GameNative.WaitForSingleObject(Handle, 3000); }
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero) { GameNative.CloseHandle(Handle); Handle = IntPtr.Zero; }
            if (Job != IntPtr.Zero) { GameNative.CloseHandle(Job); Job = IntPtr.Zero; }
        }
    }
}
