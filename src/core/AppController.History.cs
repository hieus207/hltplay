// AppController.History.cs : all matches of this PC (<profile>\stats) and sending the 4 against 4 to the web page of the group, only after the player has pasted its link.
// The program knows no address of its own: "https://host/path" or "https://host/path#code"; the code goes along, signed, and tells the page that he belongs to the group.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace DeCheLan
{
    public sealed partial class AppController : IAppHistory
    {
        PlayerKey _key; SiteState _site = new SiteState(); Timer _siteTimer; int _siteBusy;

        internal string TestPlayerId;                   // tests: a code without a key
        public string PlayerId { get { return TestPlayerId ?? (_key == null ? null : _key.Id); } }

        string SiteFile { get { return Path.Combine(_settingsStore.ProfileDir, "site.txt"); } }          // the link, then the ids of the matches the server has

        void StartHistory()
        {
            string dir = _settingsStore.ProfileDir;
            _key = PlayerKey.Load(dir, delegate(string t) { _log.Write(t); });
            _site = new SiteState { On = _key != null && Wanted() != null, Host = HostOf(Wanted()) };
            _siteTimer = new Timer(delegate { SendSite(); }, null, 4000, 600000);
        }

        string Wanted()                                         // the link, null = not connected
        {
            try { if (File.Exists(SiteFile)) using (StreamReader r = new StreamReader(SiteFile, Encoding.UTF8)) return CleanLink(r.ReadLine()); } catch (Exception) { }
            return null;
        }

        static string HostOf(string link) { return link == null ? null : new Uri(link).Host; }

        /// <summary>What the player pasted as a link we may send to: https only (http for a test on this PC), no name or password in it. null = no such link.</summary>
        public static string CleanLink(string t)
        {
            t = (t ?? "").Trim(); Uri u;
            if (t.Length == 0 || t.Length > 500) return null;
            if (t.IndexOf("://", StringComparison.Ordinal) < 0) t = "https://" + t;
            if (!Uri.TryCreate(t, UriKind.Absolute, out u) || u.UserInfo.Length > 0 || u.Host.IndexOf('.') < 0) return null;
            if (u.Scheme != "https" && (u.Scheme != "http" || u.Host != "127.0.0.1")) return null;
            return u.AbsolutePath == "/" ? new Uri(u, "/api/lan" + u.Fragment).AbsoluteUri : u.AbsoluteUri;       // the page itself was pasted
        }

        public void ConnectSite(string wish)
        {
            Post(delegate
            {
                string link = CleanLink(wish); bool on = link != null;
                if (wish != null && !on) { Tell("Link chưa đúng. Chép nguyên link người trong nhóm gửi rồi dán lại.", CheckLevel.Warn); return; }
                if (_key == null) { Tell("Không tạo được mã người chơi trên máy này, xem nhật ký.", CheckLevel.Bad); return; }
                try { if (on && Wanted() != link) File.WriteAllText(SiteFile, link + "\r\n"); else if (!on) File.Delete(SiteFile); }
                catch (Exception e) { Tell("Không lưu được lựa chọn: " + e.Message, CheckLevel.Bad); return; }
                _site = new SiteState { On = on, Host = HostOf(link), Text = on ? "Đang nối…" : null };
                if (on) SendSite();
            });
        }

        readonly Dictionary<string, KeyValuePair<DateTime, MatchStats>> _read = new Dictionary<string, KeyValuePair<DateTime, MatchStats>>();     // files already read: file name -> time of the file, numbers

        /// <summary>Newest first. Not matches with one person alone, and not the match that still runs or will be continued.</summary>
        public List<MatchStats> History()
        {
            List<MatchStats> l = new List<MatchStats>();
            RoomState room = _room; MatchStats now = _stats;
            string hide = room != null && room.Plan != null && now != null && now.MatchId == room.Plan.MatchId && !StatsVisible() ? now.MatchId : null;
            foreach (FileInfo f in StatsFiles())
            {
                try
                {
                    KeyValuePair<DateTime, MatchStats> had;
                    lock (_read) if (!_read.TryGetValue(f.Name, out had) || had.Key != f.LastWriteTimeUtc)
                    {
                        MatchStats m = CoreJson.Read<MatchStats>(File.ReadAllText(f.FullName, Encoding.UTF8));
                        _read[f.Name] = had = new KeyValuePair<DateTime, MatchStats>(f.LastWriteTimeUtc, StatsRules.Valid(m) && !m.Alone ? m : null);
                    }
                    if (had.Value != null && had.Value.MatchId != hide) l.Add(had.Value);
                }
                catch (Exception e) { _log.Write("history: " + f.Name + ": " + e.Message); }
            }
            l.Sort(delegate(MatchStats a, MatchStats b) { return b.TakenUtc.CompareTo(a.TakenUtc); });
            return l;
        }

        /// <summary>The numbers with the player codes of the members; the match knows only player numbers.</summary>
        readonly Dictionary<int, string> _codes = new Dictionary<int, string>(); string _codesOf;

        MatchStats WithIds(MatchStats m)
        {
            if (_room == null || _room.Plan == null || _room.Plan.MatchId != m.MatchId) return m;
            if (_codesOf != m.MatchId) { _codesOf = m.MatchId; _codes.Clear(); }
            Dictionary<int, string> ids = _codes;               // kept during the match: who leaves the room before the end still has his code
            foreach (Member x in _room.Members)
            {
                MemberStatus st = x.Id == _myId ? BuildStatus() : x.Status;
                if (st == null || !_room.Plan.Order.Contains(x.Id) || !StatsRules.IsCode(st.PlayerId)) continue;
                int n = st.WorldPlayer > 0 ? st.WorldPlayer : _room.Mode == MatchMode.Load ? x.SavePlayer : 0;
                if (n > 0) ids[n] = st.PlayerId;
            }
            bool more = false;
            foreach (PlayerStats p in m.Players) if (ids.ContainsKey(p.Number) && ids[p.Number] != p.Id) more = true;
            if (!more) return m;
            MatchStats r = new MatchStats { MatchId = m.MatchId, Attempt = m.Attempt, TimeMs = m.TimeMs, TakenUtc = m.TakenUtc, Final = m.Final };
            foreach (PlayerStats p in m.Players) { PlayerStats c = p.Copy(); string id; if (ids.TryGetValue(c.Number, out id)) c.Id = id; r.Players.Add(c); }
            return r;
        }

        // ------------------------------------------------------------------------------------ the page of the group: always on a thread of its own
        void SendSite()
        {
            if (_key == null || !_site.On || Interlocked.Exchange(ref _siteBusy, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string link = Wanted();
                SiteState s = new SiteState { On = true, Host = HostOf(link) };
                try
                {
                    if (link == null) return;
                    Dictionary<string, object> a = Ask(link, "hello", null);
                    s.Linked = a.ContainsKey("linked") && a["linked"] != null;
                    HashSet<string> sent = new HashSet<string>(File.ReadAllLines(SiteFile));
                    foreach (MatchStats m in History())
                    {
                        string body = StatsRules.ForSite(m, _key.Id);
                        if (body == null || sent.Contains(m.MatchId)) continue;
                        if (Wanted() != link) return;           // "Ngắt" was pressed meanwhile, or another link pasted
                        if (!s.Linked) { s.Waiting++; continue; }
                        a = Ask(link, "match", body);
                        if (Wanted() != link) return;
                        if (Equals(a["ok"], true) || Equals(a["code"], 400)) { File.AppendAllText(SiteFile, m.MatchId + "\r\n"); s.Sent++; if (!Equals(a["ok"], true)) _log.Write("site: " + m.MatchId + " refused: " + a["error"]); }
                        else s.Waiting++;
                    }
                    s.Text = !s.Linked ? "Đã gửi mã tới " + s.Host + ", chờ quản trị trang đó ghép với tên của bạn." + (s.Waiting > 0 ? " " + s.Waiting + " trận sẽ gửi sau đó." : "")
                        : s.Waiting > 0 ? s.Waiting + " trận chưa gửi được, sẽ thử lại." : "Đã nối " + s.Host + ". Trận 4v4 tự gửi khi kết thúc.";
                }
                catch (Exception e) { s.Text = "Chưa gửi được tới " + s.Host + ", sẽ thử lại sau."; _log.Write("site: " + e.Message); }
                finally { _siteBusy = 0; }
                Post(delegate { if (!_site.On) return; if (Wanted() == link) _site = s; else SendSite(); });
            });
        }

        Dictionary<string, object> Ask(string link, string kind, string match)
        {
            Uri to = new Uri(link); string code = Uri.UnescapeDataString(to.Fragment.TrimStart('#'));
            StringBuilder d = new StringBuilder("{\"v\":1,\"kind\":\"" + kind + "\",\"id\":\"" + _key.Id + "\",\"nick\":");
            CoreJson.WriteString(d, _set.Nickname ?? "");
            d.Append(",\"at\":").Append((long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds);
            if (code.Length > 0) { d.Append(",\"code\":"); CoreJson.WriteString(d, code); }
            if (match != null) d.Append(",\"match\":").Append(match);
            string data = d.Append('}').ToString();
            StringBuilder b = new StringBuilder("{\"n\":\"" + _key.N + "\",\"e\":\"" + _key.E + "\",\"sig\":\"" + _key.Sign(data) + "\",\"data\":");
            CoreJson.WriteString(b, data);
            byte[] raw = Encoding.ASCII.GetBytes(b.Append('}').ToString());

            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;       // TLS 1.2
            HttpWebRequest q = (HttpWebRequest)WebRequest.Create(to.GetLeftPart(UriPartial.Query));
            q.Method = "POST"; q.ContentType = "application/json"; q.Timeout = 15000; q.ReadWriteTimeout = 15000; q.AllowAutoRedirect = false; q.UserAgent = "DeCheLAN";
            HttpWebResponse r;
            try
            {
                using (Stream o = q.GetRequestStream()) o.Write(raw, 0, raw.Length);
                r = (HttpWebResponse)q.GetResponse();
            }
            catch (WebException e) { r = e.Response as HttpWebResponse; if (r == null) throw; }
            using (r)
            using (StreamReader t = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
            {
                Dictionary<string, object> a = new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(t.ReadToEnd()) as Dictionary<string, object>;
                if (a == null || !a.ContainsKey("ok") || (int)r.StatusCode >= 500 || (kind == "hello" && !Equals(a["ok"], true))) throw new WebException("answer " + (int)r.StatusCode);
                a["code"] = (int)r.StatusCode;
                return a;
            }
        }
    }
}
