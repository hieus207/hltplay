// Stand-in used by build.cmd only while the real class is missing in src\. Built on tests\core\Fakes.cs.
namespace HLTPlay
{
    public sealed class VirtualLan : FakeVirtualLan { public VirtualLan(string profileDir, string logFile) { } }
}
