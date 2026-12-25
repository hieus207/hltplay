// Stand-in used by build.cmd only while the real class is missing in src\. Built on tests\core\Fakes.cs.
namespace DeCheLan
{
    public sealed class RoomOptions { public int RoomPort; }
    public sealed class RoomService : FakeRoomService
    {
        public RoomService(string logFile) : base(FakeHub.Shared) { }
        public RoomService(string logFile, RoomOptions options) : base(FakeHub.Shared) { }
        public void AddProbeAddress(string address) { }
    }
}
