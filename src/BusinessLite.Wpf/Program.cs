using System.IO;
using System.Windows;

namespace BusinessLite.Wpf;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        bool test = args.SequenceEqual(new[] {"--ui-test"});
        if (!test && !args.SequenceEqual(new[] {"--development"})) return 2;
        string folder = test
            ? Path.Combine(Path.GetTempPath(), "BusinessLite-Wpf-" + Guid.NewGuid())
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BusinessLite-Development", "Wpf");
        Directory.CreateDirectory(folder);
        try
        {
            var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
            var window=new SetupWindow(Path.Combine(folder,"Development.db"),test);
            app.Run(window);
            return window.ExitCode;
        }
        finally { if(test) Directory.Delete(folder,true); }
    }
}
