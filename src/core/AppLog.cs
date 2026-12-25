// AppLog.cs : the log file of the core. One line per important step, so that a problem on somebody else's PC can be understood later.
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace DeCheLan
{
    /// <summary>Thread-safe line log with a size limit. Never throws.</summary>
    public sealed class AppLog
    {
        readonly object _lock = new object();
        readonly string _file;
        readonly long _maxBytes;
        long _written;
        public Action<string> Echo;                     // tests: also get every line

        public AppLog(string file) : this(file, 2 * 1024 * 1024) { }

        public AppLog(string file, long maxBytes)
        {
            _file = file;
            _maxBytes = maxBytes;
            try
            {
                if (!string.IsNullOrEmpty(file))
                {
                    string dir = Path.GetDirectoryName(file);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    if (File.Exists(file)) _written = new FileInfo(file).Length;
                }
            }
            catch { }
        }

        public string FilePath { get { return _file; } }

        public void Write(string text)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " core: " + (text ?? "").Replace("\r", " ").Replace("\n", " ");
            Action<string> echo = Echo;
            if (echo != null) { try { echo(line); } catch { } }
            if (string.IsNullOrEmpty(_file)) return;
            lock (_lock)
            {
                try
                {
                    if (_written > _maxBytes)
                    {
                        // keep one old file, so the disk use stays below twice the limit
                        string old = _file + ".old";
                        try { if (File.Exists(old)) File.Delete(old); File.Move(_file, old); } catch { }
                        _written = 0;
                    }
                    byte[] bytes = Encoding.UTF8.GetBytes(line + "\r\n");
                    using (FileStream fs = new FileStream(_file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                        fs.Write(bytes, 0, bytes.Length);
                    _written += bytes.Length;
                }
                catch { }
            }
        }

        public void Write(string format, params object[] args)
        {
            string s;
            try { s = string.Format(CultureInfo.InvariantCulture, format, args); }
            catch { s = format; }
            Write(s);
        }
    }

    /// <summary>Time source of the core. Tests move it by hand.</summary>
    public interface IAppClock
    {
        DateTime UtcNow { get; }
    }

    public sealed class SystemAppClock : IAppClock
    {
        // Monotonic: a change of the Windows clock during a match must not fire or freeze the time limits.
        readonly DateTime _start = DateTime.UtcNow;
        readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();
        public DateTime UtcNow { get { return _start + _watch.Elapsed; } }
    }

    public sealed class AppOptions
    {
        public IUpdater Updater;                        // null = never looks for a newer client
        public string SaveTag = "";                     // text added to save names, for two clients on one PC
        public string DesktopName;                      // null = normal desktop ; tests: hidden desktop for the game
        public int RoomPort;                            // 0 = default
        public string LogFile;                          // null = no log file
        public string ExeDir;                           // folder of the exe (nhom.txt is looked up there); null = found by itself
        public IAppClock Clock;                         // null = system clock
        public bool ManualPump;                         // tests: no own thread; the test calls Pump() and Tick()
    }
}
