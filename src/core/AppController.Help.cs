// AppController.Help.cs : the game does not open with the DirectDraw of Windows, or comes up slowly: what is offered, and what a yes does.
using System;
using System.Collections.Generic;

namespace DeCheLan
{
    public sealed partial class AppController : IAppHelp
    {
        IDdrawFile _ddraw; bool _ddrawBusy; int _ddrawFails; string _helpFor; GameVariant _launched; List<GameInstall> _xarena;

        public void UseDdraw(IDdrawFile file) { _ddraw = file; }

        /// <summary>Game folders of XArena on this PC that bring cnc-ddraw. In the background.</summary>
        List<GameInstall> XArenaFolders(List<string> folders)
        {
            List<GameInstall> l = new List<GameInstall>();
            foreach (string d in folders)
            {
                if (d.IndexOf("\\xarena\\", StringComparison.OrdinalIgnoreCase) < 0) continue;
                GameInstall g = _setupSvc.Inspect(d);
                if (g != null && g.Problem == null && g.Variants.Exists(delegate(GameVariant v) { return v.HasCncDdraw; })) l.Add(g);
            }
            return l;
        }

        /// <summary>One of them that has the same unit data as the game that made trouble, else the room could not play with it.</summary>
        GameInstall XArenaFor(GameVariant v)
        {
            if (_xarena == null || v == null) return null;
            return _xarena.Find(delegate(GameInstall g) { return !string.Equals(g.Dir.TrimEnd('\\'), (_set.GameDir ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                && g.Variants.Exists(delegate(GameVariant w) { return w.HasCncDdraw && w.DataGroup == v.DataGroup; }); });
        }

        void OnHelp(GameStatus old, GameStatus g)
        {
            if (g.Phase == GamePhase.Failed && old.Phase != GamePhase.Failed && GameHelp.IsDdraw(g.Error)) { _ddrawFails++; _log.Write("help: DirectDraw did not open the game, " + _ddrawFails); }
            else if (g.Phase == GamePhase.InLobby && old.Phase != GamePhase.InLobby) _ddrawFails = 0;
            if (g.SlowUps > old.SlowUps) { _set.SlowUps += g.SlowUps - old.SlowUps; SaveSettings(); _log.Write("help: the game came up slowly, " + _set.SlowUps); }
        }

        /// <summary>The offer for now. Never while a game of ours is open: the question would take the front from it.</summary>
        HelpAsk HelpNow()
        {
            if (_ddraw == null || _ddrawBusy || _launched == null || GameBusy || (_room != null && _room.Phase != RoomPhase.Waiting)) return null;
            string k = GameHelp.Next(_ddrawFails, _set.SlowUps, _launched.HasCncDdraw || _set.UseDdraw, XArenaFor(_launched) != null, _set.Display, _set.HelpSaid);
            if (k != _helpFor) { _helpFor = k; if (k != null) _log.Write("help: offers " + k); }
            return k == null ? null : GameHelp.Question(k);
        }

        public void AnswerHelp(string key, bool yes)
        {
            Post(delegate
            {
                HelpAsk now = HelpNow(); if (now == null || now.Key != key) return;
                _log.Write("help: " + key + " " + (yes ? "yes" : "no"));
                GameInstall x = key == "xarena" ? XArenaFor(_launched) : null;
                _set.SlowUps = 0; _ddrawFails = 0;
                if (key != "cnc" || !yes) _set.HelpSaid = GameHelp.Say(_set.HelpSaid, key);        // a download that fails may be offered again
                SaveSettings(); _dirty = true;
                if (!yes) return;
                if (key == "borderless") { _set.Display = DisplayMode.Borderless; SaveSettings(); Tell("Đã đổi sang không viền, dùng từ lần mở game sau.", CheckLevel.Ok); }
                else if (key == "xarena") { SetGameDir(x.Dir); Tell("Đã đổi sang thư mục game của XArena, dùng từ lần mở game sau.", CheckLevel.Ok); }
                else InstallDdraw();
            });
        }

        void InstallDdraw()
        {
            _ddrawBusy = true; string bad = null;
            Tell("Đang tải cnc-ddraw…", CheckLevel.Ok);
            Background("cnc-ddraw", delegate { bad = _ddraw.Install(null); }, delegate
            {
                _ddrawBusy = false; _dirty = true;
                if (bad != null) { Tell(bad, CheckLevel.Bad); return; }
                _set.UseDdraw = true; _set.HelpSaid = GameHelp.Say(_set.HelpSaid, "cnc"); SaveSettings();
                Tell("Đã cài cnc-ddraw. Bấm Bắt đầu để vào lại.", CheckLevel.Ok);
            });
        }

        /// <summary>Whether this start goes with cnc-ddraw. A file that is gone or changed is not fetched again and not used.</summary>
        bool DdrawFits(GameVariant v)
        {
            if (!_set.UseDdraw || _ddraw == null || v.HasCncDdraw) return false;
            string bad = _ddraw.Problem();
            if (bad == null) return true;
            _log.Write("help: cnc-ddraw is not used: " + bad);
            Tell("Không dùng cnc-ddraw lần này: file đã bị xoá hoặc bị đổi (có thể do phần mềm diệt virus), hoặc HLTPlay đang chạy bằng quyền quản trị.", CheckLevel.Warn);
            return false;
        }

        public void RemoveDdraw()
        {
            Post(delegate
            {
                if (GameBusy) { Tell("Đang có game chạy nên chưa gỡ được. Đóng game rồi bấm lại.", CheckLevel.Warn); return; }
                try { if (_ddraw != null) _ddraw.Remove(); }
                catch (Exception e) { _log.Write("help: remove: " + e.Message); Tell("Chưa gỡ được cnc-ddraw: " + e.Message, CheckLevel.Bad); return; }
                _set.UseDdraw = false; _set.HelpSaid = null; SaveSettings(); _dirty = true;
                Tell("Đã gỡ cnc-ddraw.", CheckLevel.Ok);
            });
        }
    }
}
