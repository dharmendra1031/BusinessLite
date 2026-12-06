using System.Globalization;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Diagnostics;

public enum DiagnosticOperation
{
    ApplicationStart, ApplicationStop, ProductSave, ProductSearch,
    DeveloperLogin, OwnerLogin, OwnerSelection, BusinessSetup, BusinessList, ModuleSave,
    LicenceVerification, InstallationSetup
}

// Local, bounded, best-effort diagnostics. Never accepts free-form log messages.
public static class LocalDiagnostics
{
    private const long MaximumBytes = 1024 * 1024;
    private static readonly object Gate = new();
    private static string? directory;

    public static void Initialize(string folder)
    {
        lock (Gate) directory = folder;
    }

    public static void Stop()
    {
        lock (Gate) directory = null;
    }

    public static void Record(DiagnosticOperation operation, Exception? exception = null)
    {
        if (!Enum.IsDefined(operation)) return;
        lock (Gate)
        {
            if (directory is null) return;
            try
            {
                Directory.CreateDirectory(directory);
                string current = Path.Combine(directory, "application.log");
                string previous = Path.Combine(directory, "application.previous.log");
                if (File.Exists(current) && new FileInfo(current).Length >= MaximumBytes)
                    File.Move(current, previous, overwrite: true);

                // Do not record exception messages, paths, stack traces or user input.
                string outcome = exception switch
                {
                    SqliteException sqlite => FormattableString.Invariant($"SQLite {sqlite.SqliteErrorCode}/{sqlite.SqliteExtendedErrorCode}"),
                    UnauthorizedAccessException => "AccessDenied",
                    ArgumentException => "InvalidArgument",
                    InvalidOperationException => "InvalidOperation",
                    IOException => "IOError",
                    null => "Event",
                    _ => "UnexpectedFailure"
                };
                string line = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)
                    + " | " + operation + " | " + outcome + Environment.NewLine;
                File.AppendAllText(current, line);
            }
            catch (IOException) { /* Logging must not alter a transaction result. */ }
            catch (UnauthorizedAccessException) { }
        }
    }
}
