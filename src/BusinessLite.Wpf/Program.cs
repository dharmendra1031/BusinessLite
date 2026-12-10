using BusinessLite.Core.Setup;
using BusinessLite.Licensing;
using BusinessLite.Core.Diagnostics;

using System.IO;
using System.Windows;

namespace BusinessLite.Wpf;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
#if BUSINESSLITE_UI_SMOKE
        bool test = args.SequenceEqual(new[] {"--ui-test"});
#else
        const bool test = false;
#endif
        if (!test && !args.SequenceEqual(new[] { "--development" })) return 2;
        string folder = test
            ? Path.Combine(Path.GetTempPath(), "BusinessLite-Wpf-" + Guid.NewGuid())
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BusinessLite-Development", "Wpf");
        Directory.CreateDirectory(folder);
        LocalDiagnostics.Initialize(Path.Combine(folder, "logs"));
        LocalDiagnostics.Record(DiagnosticOperation.ApplicationStart);
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            var licence = new OfflineLicense(Path.Combine(folder, "licence.state"));
            using var workspace = new DevelopmentWorkspace(Path.Combine(folder, "BusinessLite.db"), () => licence.Check().IsValid);
            var window = new SetupWindow(workspace, licence, test);
            app.Run(window);
            return window.ExitCode;
        }
        finally
        {
            LocalDiagnostics.Record(DiagnosticOperation.ApplicationStop);
            LocalDiagnostics.Stop();
#if BUSINESSLITE_UI_SMOKE
            if (test) Directory.Delete(folder, true);
#endif
        }
    }
}
