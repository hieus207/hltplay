// Stand-in used by build.cmd only while the real class is missing in src\. Built on tests\core\Fakes.cs.
namespace DeCheLan
{
    public sealed class SaveStore : FakeSaveStore { public SaveStore(string profileDir, string saveTag) : base(profileDir, saveTag) { Current = this; } }
}
