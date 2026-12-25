// Stand-in used by build.cmd only while the real class is missing in src\. Built on tests\core\Fakes.cs.
namespace DeCheLan
{
    public static class UiHost
    {
        public static string LogFile;
        public static void Run(IApp app) { System.Console.Error.WriteLine("Bản dựng này chưa có giao diện (stand-in). Dùng --headless."); }
        public static void RenderScenes(string outDir) { System.Console.Error.WriteLine("Bản dựng này chưa có giao diện (stand-in)."); }
    }
}
