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
        bool test = args.SequenceEqual(new[] {"--ui-test"});
        if (!test && !args.SequenceEqual(new[] {"--development"})) return 2;
        string folder = test
            ? Path.Combine(Path.GetTempPath(), "BusinessLite-WinForms-" + Guid.NewGuid())
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BusinessLite-Development", "WinForms");
        Directory.CreateDirectory(folder);
        try
        {
            using var window = new SetupForm(Path.Combine(folder, "Development.db"), test);
            Application.Run(window);
            return window.ExitCode;
        }
        finally { if (test) Directory.Delete(folder, true); }
    }
}
