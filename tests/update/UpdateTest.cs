// UpdateTest.cs : opens an old client on a hidden desktop, presses the button of the update banner, checks that the new one runs from the same file.
// UpdateTest.exe <DeCheLAN.exe of the old version> <profile folder> <http://127.0.0.1:port/> <new version>
using System; using System.Diagnostics; using System.IO; using System.Runtime.InteropServices; using System.Threading; using System.Windows.Automation;
class T {
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct SI { public int cb; public string r, desk, title; public int x, y, w, h, cx, cy, fill, flags; public short show, r2; public IntPtr r3, i, o, e; }
  struct PI { public IntPtr hp, ht; public int pid, tid; }
  [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CreateProcessW(string app, string cmd, IntPtr a, IntPtr b, bool inh, int fl, IntPtr env, string dir, ref SI si, out PI pi);
  [DllImport("user32", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr CreateDesktopW(string n, IntPtr a, IntPtr b, int f, uint acc, IntPtr sa);
  [DllImport("user32", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr h);
  static int fail; static void Ok(bool b, string s) { Console.WriteLine((b ? "ok    " : "FAIL  ") + s); if (!b) fail++; }
  static AutomationElement Find(int pid, string name, int ms) {
    for (int t = Environment.TickCount; Environment.TickCount - t < ms; Thread.Sleep(300)) try {
      foreach (AutomationElement w in AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, pid))) {
        AutomationElement b = w.FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)));
        if (b != null && !b.Current.IsOffscreen) return b; } } catch (Exception) { }
    return null; }
  static int Main(string[] a) { int r = 9; Thread t = new Thread(delegate() { r = Run(a); }); t.SetApartmentState(ApartmentState.MTA); t.Start(); t.Join(); return r; }
  static int Run(string[] a) {
    IntPtr d = CreateDesktopW("aoeupd", IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
    if (!SetThreadDesktop(d)) { Console.WriteLine("no desktop"); return 9; }
    SI si = new SI(); si.cb = Marshal.SizeOf(typeof(SI)); si.desk = "WinSta0\\aoeupd"; PI pi;
    if (!CreateProcessW(a[0], "\"" + a[0] + "\" --profile \"" + a[1] + "\" --update-test " + a[2], IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, Path.GetDirectoryName(a[0]), ref si, out pi)) { Console.WriteLine("not started"); return 9; }
    Process old = Process.GetProcessById(pi.pid), fresh = null;
    try {
      Ok(true, "old version " + FileVersionInfo.GetVersionInfo(a[0]).FileVersion + " open, pid " + pi.pid);
      AutomationElement b = Find(pi.pid, "Cập nhật ngay", 25000);
      Ok(b != null, "banner with the button is there"); if (b == null) return 1;
      // right after the start Windows sometimes hands out its old kind of element, which needs a global hot key another program may hold: look again
      for (int i = 0; ; i++) try { ((InvokePattern)b.GetCurrentPattern(InvokePattern.Pattern)).Invoke(); break; }
        catch (Exception e) { Console.WriteLine("      press " + i + ": " + e.GetType().Name + " " + e.Message); if (i == 9) throw; Thread.Sleep(1000); b = Find(pi.pid, "Cập nhật ngay", 3000) ?? b; }
      Ok(old.WaitForExit(30000), "old one closed itself");
      Thread.Sleep(3000);       // the update of an old version starts the new one twice (Program.cs, "--after")
      for (int i = 0; i < 40 && fresh == null; i++) { Thread.Sleep(250); foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(a[0]))) try { if (string.Equals(p.MainModule.FileName, a[0], StringComparison.OrdinalIgnoreCase)) fresh = p; } catch (Exception) { } }
      Ok(fresh != null, "new one runs from the same file");
      Ok(FileVersionInfo.GetVersionInfo(a[0]).FileVersion == a[3] + ".0", "the file is version " + FileVersionInfo.GetVersionInfo(a[0]).FileVersion);
      Thread.Sleep(5000); if (fresh != null) fresh.Refresh();
      Ok(fresh != null && !fresh.HasExited, "it stays open"); Ok(!File.Exists(a[0] + ".old") && !File.Exists(a[0] + ".new"), "no old file left");
      Ok(fresh != null && Find(fresh.Id, "Cập nhật ngay", 6000) == null, "no banner any more");
    } finally { foreach (Process p in new[] { old, fresh }) try { if (p != null && !p.HasExited) p.Kill(); } catch (Exception) { } }
    Console.WriteLine(fail == 0 ? "ALL OK" : fail + " FAILED"); return fail; } }
