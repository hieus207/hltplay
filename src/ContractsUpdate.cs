// ContractsUpdate.cs : the client looks on its web page for a newer version of itself and replaces itself when the player says so.
using System;

namespace DeCheLan
{
    public enum UpdatePhase { Available, Downloading, Restarting, Failed }

    public sealed class UpdateState                     // immutable snapshot
    {
        public UpdatePhase Phase;
        public string Version;                          // "0.2.0"
        public string Notes;                            // one line, Vietnamese; may be null
        public int Percent;                             // while Downloading
        public string Error;                            // Failed: what happened and what to do
    }

    /// <summary>AppController implements this next to IApp; the window casts.</summary>
    public interface IAppUpdate
    {
        void InstallUpdate();                           // download, check, replace, start again; refused in a room or while a game runs
        void CheckUpdate();                             // look now and say what was found
        event Action ExitWanted;                        // the new version was started: close the window now; any thread
    }
}
