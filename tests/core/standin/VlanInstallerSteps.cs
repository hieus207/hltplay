// Stand-in used by build.cmd only while the real class is missing in src\. Built on tests\core\Fakes.cs.
namespace DeCheLan
{
    internal static partial class VlanInstaller
    {
        public static string StartElevated(System.Action<string> log) { return "Bản dựng này chưa có bước cài mạng LAN ảo."; }
        public static int Install(System.Action<string> log) { return 0; }
        public static int Remove(System.Action<string> log) { return 0; }
    }
}
