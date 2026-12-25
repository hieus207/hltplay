// Stand-in used by build.cmd only while the real class is missing in src\. Built on tests\core\Fakes.cs.
namespace DeCheLan
{
    public sealed class SettingsStore : FakeSettingsStore { public SettingsStore(string profileDirOrNull) : base(profileDirOrNull) { } }
}
