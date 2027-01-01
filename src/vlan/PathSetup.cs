// PathSetup.cs : the client's side of the path service, and the elevated step that installs it. The service itself is in PathHost.cs.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Reflection;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace HLTPlay
{
    internal static class PathSetup
    {
        public const string Service = "DeCheLanPath", Pipe = "DeCheLAN-path";
        static string Folder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "DeCheLAN"); } }     // only administrators can write there
        public static string Exe { get { return Path.Combine(Folder, "DeCheLAN-path.exe"); } }

        public static bool Installed
        {
            get
            {
                try { using (RegistryKey lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32)) using (RegistryKey k = lm.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + Service)) return k != null && File.Exists(Exe); }
                catch (SystemException) { return false; }
            }
        }

        /// <summary>The installed service knows the order "addr" (GroupCard.cs), since 0.3.6. false with an older one: the group works the old, slow way.</summary>
        public static bool GivesAddress
        {
            get
            {
                if (!Installed) return false;
                try { FileVersionInfo v = FileVersionInfo.GetVersionInfo(Exe); return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart) >= new Version(0, 3, 6); }
                catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
            }
        }

        /// <summary>The installed service knows the order "ip6" (Ip6.cs), since 0.3.18.</summary>
        public static bool GivesIp6
        {
            get
            {
                if (!Installed) return false;
                try { FileVersionInfo v = FileVersionInfo.GetVersionInfo(Exe); return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart) >= new Version(0, 3, 18); }
                catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
            }
        }

        /// <summary>Only addresses of the group network, written the normal way.</summary>
        public static bool InGroup(string ip)
        {
            IPAddress a; if (string.IsNullOrEmpty(ip) || !IPAddress.TryParse(ip, out a) || a.ToString() != ip) return false;
            byte[] b = a.GetAddressBytes(); return b.Length == 4 && b[0] == 29 && !(b[1] == 0 && b[2] == 0 && b[3] == 0) && !(b[1] == 255 && b[2] == 255 && b[3] == 255);
        }

        static int Sc(Action<string> log, string args)
        {
            using (Process p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), args) { UseShellExecute = false, CreateNoWindow = true }))
            { p.WaitForExit(); log("path: sc " + args.Split(' ')[0] + " -> " + p.ExitCode); return p.ExitCode; }
        }

        static void StopService(Action<string> log)
        {
            try { using (var s = new ServiceController(Service)) { if (s.Status == ServiceControllerStatus.Stopped) return; s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); } }
            catch (InvalidOperationException) { } catch (System.ServiceProcess.TimeoutException) { log("path: the service does not stop"); }
        }

        /// <summary>Elevated. Copies this program to a place no normal program can change and makes it a service that runs only while a client needs it.</summary>
        public static int Install(Action<string> log)
        {
            try
            {
                StopService(log);
                Directory.CreateDirectory(Folder);
                File.Copy(Assembly.GetEntryAssembly().Location, Exe, true);
                string bin = "\"\\\"" + Exe + "\\\" --path-service\"";
                int rc = Sc(log, "create " + Service + " binPath= " + bin + " start= demand obj= LocalSystem DisplayName= \"HLTPlay: noi vong trong mang nhom\"");
                if (rc == 1073) rc = Sc(log, "config " + Service + " binPath= " + bin + " start= demand obj= LocalSystem");
                if (rc != 0) return 31;
                // whoever sits at the PC may start it and look at it, nothing else
                if (Sc(log, "sdset " + Service + " D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWRPLOCRRC;;;IU)") != 0) return 32;
                return 0;
            }
            catch (IOException e) { log("path: " + e.Message); return 33; }
            catch (UnauthorizedAccessException e) { log("path: " + e.Message); return 34; }
        }

        public static void Remove(Action<string> log)
        {
            if (!Installed) return;
            StopService(log); Sc(log, "delete " + Service);
            try { File.Delete(Exe); } catch (IOException e) { log("path: " + e.Message); } catch (UnauthorizedAccessException e) { log("path: " + e.Message); }
        }
    }

    /// <summary>Keeps the wanted state, starts the service when there is something to do and repeats the state every few seconds; silence makes the service put everything back.</summary>
    internal sealed class PathService : IPathService
    {
        readonly Action<string> _log; readonly object _l = new object(); readonly AutoResetEvent _wake = new AutoResetEvent(false);
        string _want = PathHost.Nothing; volatile bool _end, _forwarding; Thread _t; string _said;
        string _order, _orderAnswer; readonly ManualResetEvent _orderDone = new ManualResetEvent(false); readonly object _one = new object();

        public PathService(Action<string> log) { _log = log; }
        public bool Installed { get { return PathSetup.Installed; } }
        public bool Old { get { return PathSetup.Installed && !PathSetup.GivesAddress; } }
        public bool Fits(string ip) { return PathSetup.InGroup(ip); }
        public bool Forwarding { get { return _forwarding; } }
        public Ip6State Ip6Look() { return HLTPlay.Ip6.Look(); }
        public bool Ip6Ready { get { return PathSetup.GivesIp6; } }

        /// <summary>Goes over the same talk as the ways: the service takes one client at a time.</summary>
        public string Ip6(bool on)
        {
            if (!PathSetup.GivesIp6) return "old";
            lock (_one)
            {
                lock (_l)
                {
                    if (_end) return "ended";
                    _order = on ? HLTPlay.Ip6.OrderOn : HLTPlay.Ip6.OrderOff; _orderAnswer = null; _orderDone.Reset();
                    if (_t == null) { _t = new Thread(Work) { IsBackground = true, Name = "path" }; _t.Start(); }
                }
                _wake.Set();
                if (!_orderDone.WaitOne(20000)) { lock (_l) _order = null; return "no answer"; }
                lock (_l) return _orderAnswer == HLTPlay.Ip6.Done ? null : _orderAnswer ?? "no answer";
            }
        }

        public string InstallWithAdmin()
        {
            try
            {
                using (Process p = Process.Start(new ProcessStartInfo(Assembly.GetEntryAssembly().Location, "--path-setup") { UseShellExecute = true, Verb = "runas" }))
                {
                    if (!p.WaitForExit(60000)) return "Bước cài phần nối vòng lâu quá 1 phút. Thử lại sau.";
                    return p.ExitCode == 0 ? null : "Windows chưa cài được phần nối vòng (mã " + p.ExitCode + "). Trận vẫn chơi được qua ZeroTier.";
                }
            }
            catch (Win32Exception e) { return e.NativeErrorCode == 1223 ? "Bạn đã chọn No nên phần nối vòng chưa được cài. Trận vẫn chơi được qua ZeroTier." : "Không mở được bước cài: " + e.Message; }
        }

        public void Want(Dictionary<string, string> routes, bool forward)
        {
            string w = PathHost.Write(routes, forward);
            lock (_l)
            {
                if (w == _want) return;
                _want = w; if (!forward) _forwarding = false;
                _log("path: wanted " + w);
                if (_t == null && w != PathHost.Nothing) { _t = new Thread(Work) { IsBackground = true, Name = "path" }; _t.Start(); }
            }
            _wake.Set();
        }

        void Say(string s) { if (s != _said) { _said = s; _log("path: " + s); } }

        void Work()
        {
            while (!_end)
            {
                try
                {
                    string w, ord; lock (_l) { w = _want; ord = _order; }
                    if (w == PathHost.Nothing && ord == null) { _wake.WaitOne(2000); continue; }
                    using (var s = new ServiceController(PathSetup.Service)) if (s.Status == ServiceControllerStatus.Stopped) { s.Start(); s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(10)); }
                    using (var p = new NamedPipeClientStream(".", PathSetup.Pipe, PipeDirection.InOut, PipeOptions.None, System.Security.Principal.TokenImpersonationLevel.Anonymous))
                    {
                        p.Connect(5000); var r = new StreamReader(p, Encoding.ASCII); var o = new StreamWriter(p, Encoding.ASCII) { AutoFlush = true, NewLine = "\n" };
                        while (!_end)
                        {
                            lock (_l) { w = _want; ord = _order; }
                            if (ord != null)
                            {
                                o.WriteLine(ord); string x = r.ReadLine(); if (x == null) throw new IOException("the service ended the talk");
                                lock (_l) { _orderAnswer = x; _order = null; }
                                _orderDone.Set(); _log("path: " + ord + " -> " + x);
                            }
                            o.WriteLine(w); string a = r.ReadLine(); if (a == null) throw new IOException("the service ended the talk");
                            lock (_l) if (w == _want) _forwarding = a.StartsWith("ok 1", StringComparison.Ordinal);
                            Say("service answers " + a);
                            if (w == PathHost.Nothing) break;                       // everything is put back, the service ends by itself
                            _wake.WaitOne(4000);
                        }
                    }
                }
                catch (Exception e)                                                 // tried again; the match goes over ZeroTier meanwhile
                {
                    _forwarding = false; Say("no service: " + e.Message + (e.InnerException == null ? "" : " / " + e.InnerException.Message)); _wake.WaitOne(5000);
                }
            }
        }

        public void Dispose()                                                       // the open pipe closes with the program at the latest; then the service puts everything back
        {
            lock (_l) _want = PathHost.Nothing;
            _wake.Set(); if (_t != null) _t.Join(1500); _end = true; _wake.Set();
        }
    }
}
