// Headless.cs : the client without a window, for end-to-end tests.
// In : one command per line. The command is the name of the IApp / IAppVlan method (case does not matter), then its arguments:
//        SetNickname Tùng | SetGameDir E:\AoE | SetAdapter <id> | SetDisplay Full|Window|Borderless | RecheckSetup | FixSetup | GoHome | OpenSetup
//        RefreshRooms | CreateRoom <name> | JoinRoom <room id, name or number in the list> | JoinByIp <ip[:port]> | OpenRoomForResume | LeaveRoom
//        SendChat <text> | SetMode New|Load | ChooseSave <hash> | SetDataGroup <group> | AssignSavePlayer <memberId> <number> | MoveMember <memberId> <seat>
//        Kick <memberId> | StartMatch | AbortStart | ResumeAfterDrop | SaveNow | SetPaused 1|0 | ShowGame | CloseGame
//        InstallVlan | NewGroup | SetGroupCode <code> | ReconnectVlan
//        state (print the state now) | quit
//      An argument may be written as a JSON string ("T\u00f9ng") when the console cannot carry the letters.
// Out: one JSON object per line: the whole AppState whenever it changed (first field "Page"),
//      {"Notice":"...","Level":"Warn"} for a notice, {"Error":"..."} for a command that was not understood.
//      Everything outside ASCII is written as \uXXXX, so any code page works.
#if !RELEASE
using System;
using System.IO;
using System.Text;
using System.Threading;

namespace DeCheLan
{
    public static class Headless
    {
        public static int Run(AppController app, TextReader input, TextWriter output)
        {
            object gate = new object();
            AutoResetEvent wake = new AutoResetEvent(false);
            bool end = false, force = false;
            string last = null;

            app.Notice += delegate(string text, CheckLevel level)
            {
                StringBuilder sb = new StringBuilder("{\"Notice\":");
                CoreJson.WriteString(sb, text ?? "");
                sb.Append(",\"Level\":\"").Append(level).Append("\"}");
                lock (gate) { output.WriteLine(sb.ToString()); output.Flush(); }
            };
            app.Changed += delegate { wake.Set(); };

            Thread writer = new Thread(delegate()
            {
                while (!end)
                {
                    wake.WaitOne(500);
                    string json;
                    try { json = CoreJson.Write(app.State); } catch (Exception e) { json = "{\"Error\":\"" + e.GetType().Name + "\"}"; }
                    lock (gate)
                    {
                        if (json == last && !force) continue;
                        force = false; last = json;
                        output.WriteLine(json); output.Flush();
                    }
                }
            }) { IsBackground = true, Name = "headless-out" };
            writer.Start();

            while (true)
            {
                string line;
                try { line = input.ReadLine(); } catch { line = null; }
                if (line == null) break;                // the test closed our input: end like "quit"
                line = line.Trim();
                if (line.Length == 0) continue;
                string cmd = line, arg = "";
                int sp = line.IndexOf(' ');
                if (sp > 0) { cmd = line.Substring(0, sp); arg = Unquote(line.Substring(sp + 1).Trim()); }
                cmd = cmd.ToLowerInvariant();
                if (cmd == "quit") break;
                if (cmd == "state") { lock (gate) force = true; wake.Set(); continue; }
                string error = null;
                try { error = Do(app, cmd, arg); } catch (Exception e) { error = e.Message; }
                if (error != null)
                {
                    StringBuilder sb = new StringBuilder("{\"Error\":");
                    CoreJson.WriteString(sb, error);
                    sb.Append('}');
                    lock (gate) { output.WriteLine(sb.ToString()); output.Flush(); }
                }
            }
            end = true; wake.Set();
            writer.Join(2000);
            Thread.Sleep(150);                          // let the last command be handled, then show where it ended
            try
            {
                string final = CoreJson.Write(app.State);
                lock (gate) { if (final != last) { output.WriteLine(final); output.Flush(); } }
            }
            catch { }
            return 0;
        }

        static string Unquote(string s)
        {
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"')
            {
                try { object v = CoreJson.Parse(s); if (v is string) return (string)v; } catch { }
            }
            return s;
        }

        static bool Flag(string s)
        {
            s = s.ToLowerInvariant();
            return s == "1" || s == "true" || s == "on" || s == "yes";
        }

        static string Do(AppController app, string cmd, string arg)
        {
            switch (cmd)
            {
                case "setnickname": app.SetNickname(arg); return null;
                case "setgamedir": app.SetGameDir(arg); return null;
                case "setsavedir": app.SetSaveDir(arg); return null;
                case "setadapter": app.SetAdapter(arg); return null;
                case "setdisplay": app.SetDisplay((DisplayMode)Enum.Parse(typeof(DisplayMode), arg, true)); return null;
                case "rechecksetup": app.RecheckSetup(); return null;
                case "fixsetup": app.FixSetup(); return null;
                case "gohome": app.GoHome(); return null;
                case "opensetup": app.OpenSetup(); return null;
                case "refreshrooms": app.RefreshRooms(); return null;
                case "createroom": app.CreateRoom(arg); return null;
                case "joinroom":
                {
                    AppState s = app.State;
                    int n = CoreUtil.ParseInt(arg, -1);
                    for (int i = 0; i < s.Rooms.Count; i++)
                        if (s.Rooms[i].RoomId == arg || s.Rooms[i].Name == arg || n == i + 1) { app.JoinRoom(s.Rooms[i]); return null; }
                    return "no such room in the list: " + arg;
                }
                case "joinbyip": app.JoinByIp(arg); return null;
                case "openroomforresume": app.OpenRoomForResume(); return null;
                case "leaveroom": app.LeaveRoom(); return null;
                case "setready": return null;                                        // gone since 0.3.3, old scripts still send it
                case "sendchat": app.SendChat(arg); return null;
                case "setmode": app.SetMode((MatchMode)Enum.Parse(typeof(MatchMode), arg, true)); return null;
                case "choosesave": app.ChooseSave(arg); return null;
                case "setdatagroup": app.SetDataGroup(arg); return null;
                case "assignsaveplayer":
                {
                    string[] p = arg.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length != 2) return "AssignSavePlayer <memberId> <number>";
                    app.AssignSavePlayer(p[0], CoreUtil.ParseInt(p[1], 0));
                    return null;
                }
                case "movemember":
                {
                    string[] p = arg.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (p.Length != 2) return "MoveMember <memberId> <seat>";
                    app.MoveMember(p[0], CoreUtil.ParseInt(p[1], 0));
                    return null;
                }
                case "kick": app.Kick(arg); return null;
                case "startmatch": app.StartMatch(); return null;
                case "abortstart": app.AbortStart(); return null;
                case "resumeafterdrop": app.ResumeAfterDrop(); return null;
                case "invite": ((IAppPeople)app).Invite(arg); return null;
                case "answerinvite": ((IAppPeople)app).AnswerInvite(arg, true); return null;
                case "refuseinvite": ((IAppPeople)app).AnswerInvite(arg, false); return null;
                case "playonafterdrop": app.PlayOnAfterDrop(); return null;
                case "savenow": app.SaveNow(); return null;
                case "setpaused": app.SetPaused(Flag(arg)); return null;
                case "showgame": app.ShowGame(); return null;
                case "closegame": app.CloseGame(); return null;
                case "installvlan": app.InstallVlan(); return null;
                case "newgroup": app.NewGroup(); return null;
                case "setgroupcode": app.SetGroupCode(arg); return null;
                case "reconnectvlan": app.ReconnectVlan(); return null;
                case "connectsite": ((IAppHistory)app).ConnectSite(arg == "0" ? null : arg); return null;
            }
            return "unknown command: " + cmd;
        }
    }
}
#endif
