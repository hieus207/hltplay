// Stand-in used by build.cmd only while the real class is missing in src\. Built on tests\core\Fakes.cs.
namespace DeCheLan
{
    public sealed class GameDriver : FakeGameDriver { public GameDriver(string workDir, string logFile) : base(FakeGames.Shared) { FakeGames.Shared.AutoRun(); } }
}
