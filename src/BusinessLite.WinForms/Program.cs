using BusinessLite.Core.Setup;
using BusinessLite.Licensing;
using BusinessLite.Core.Diagnostics;

namespace BusinessLite.WinForms;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // Development-only host. No production DB path or automatic recovery.
#if BUSINESSLITE_UI_SMOKE
        bool test = args.SequenceEqual(new[] {"--ui-test"});
#else
        const bool test = false;
#endif
        if (!test && !args.SequenceEqual(new[] { "--development" })) return 2;
        string folder = test
            ? Path.Combine(Path.GetTempPath(), "BusinessLite-WinForms-" + Guid.NewGuid())
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BusinessLite-Development", "WinForms");
        Directory.CreateDirectory(folder);
        LocalDiagnostics.Initialize(Path.Combine(folder, "logs"));
        LocalDiagnostics.Record(DiagnosticOperation.ApplicationStart);
        try
        {
            using var workspace = new DevelopmentWorkspace(Path.Combine(folder, "Development.db"));
            var licence = new OfflineLicense(Path.Combine(folder, "licence.state"));
            using var window = new SetupForm(workspace, licence, test);
            Application.Run(window);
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
