// AppController.Update.cs : when to look for a newer client, and the walk of an update (Updater.cs does the work).
using System;

namespace DeCheLan
{
    public sealed partial class AppController
    {
        UpdateState _update;
        UpdateInfo _updateInfo;
        DateTime _updateNext = DateTime.MinValue;
        bool _updateBusy, _updateAsked;
        public event Action ExitWanted;

        string _updateError;

        public void CheckUpdate() { Post(delegate { _updateAsked = true; _updateNext = DateTime.MinValue; }); }

        void UpdateStep(DateTime now)
        {
            if (_opt.Updater == null || _updateBusy || now < _updateNext) return;
            _updateNext = now.AddMinutes(2);
            bool asked = _updateAsked; _updateAsked = false;
            _updateBusy = true;
            UpdateInfo found = null; string error = null;
            Background("update check", delegate { found = _opt.Updater.Check(out error); }, delegate
            {
                _updateBusy = false;
                if (error != null)                                                  // no Internet is no reason to disturb anybody
                {
                    if (asked || error != _updateError) _log.Write("update: " + error);
                    _updateError = error;
                    if (asked) Tell("Chưa hỏi được trang tải (" + error + "). Kiểm tra mạng rồi thử lại.", CheckLevel.Warn);
                    return;
                }
                _updateError = null;
                if (asked) Tell(found == null ? "Bạn đang dùng bản mới nhất (" + Updater.Own.ToString(3) + ")." : "Có bản mới " + found.Version + ". Bấm «Cập nhật ngay» ở trên cùng.", CheckLevel.Ok);
                if (found == null) return;
                if (_updateInfo == null || _updateInfo.Version != found.Version) _log.Write("update: version " + found.Version + " is out");
                _updateInfo = found;
                if (_update == null || _update.Version != found.Version) _update = new UpdateState { Phase = UpdatePhase.Available, Version = found.Version, Notes = found.Notes };
            });
        }

        public void InstallUpdate()
        {
            Post(delegate
            {
                if (_updateInfo == null || _updateBusy) return;
                if (_room != null || _busy != null) { Tell("Rời phòng rồi cập nhật, để trận của cả phòng không bị ngắt.", CheckLevel.Warn); return; }
                if (GameBusy || _setupBusy) { Tell("Đóng game rồi cập nhật.", CheckLevel.Warn); return; }
                _updateBusy = true;
                UpdateInfo u = _updateInfo; string error = null;
                _update = new UpdateState { Phase = UpdatePhase.Downloading, Version = u.Version, Notes = u.Notes };
                _busy = "Đang tải bản " + u.Version + "…"; _busySince = _clock.UtcNow.AddMinutes(10);    // the limit of joining a room must not end this
                Background("update", delegate
                {
                    int shown = -1;
                    error = _opt.Updater.Install(u, delegate(int percent)
                    {
                        if (percent == shown) return;
                        shown = percent;
                        Post(delegate { if (_update != null && _update.Phase == UpdatePhase.Downloading) { _update = new UpdateState { Phase = UpdatePhase.Downloading, Version = u.Version, Notes = u.Notes, Percent = percent }; _busy = "Đang tải bản " + u.Version + "… " + percent + "%"; } });
                    });
                }, delegate
                {
                    _updateBusy = false; _busy = null;
                    if (error != null)
                    {
                        _log.Write("update: failed: " + error);
                        _update = new UpdateState { Phase = UpdatePhase.Failed, Version = u.Version, Notes = u.Notes, Error = error };
                        Tell(error, CheckLevel.Bad);
                        return;
                    }
                    _log.Write("update: " + u.Version + " was started, this one ends");
                    _update = new UpdateState { Phase = UpdatePhase.Restarting, Version = u.Version };
                    Action h = ExitWanted;
                    if (h != null) h();
                });
            });
        }
    }
}
