using BusinessLite.Core.Database;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

public static partial class DeveloperSetup
{
    // A disposable, separately named snapshot; no import or live schema editing.
    public static string CreateDatabaseStudioCopy(string path, string developerUsername,
        string developerPassword, string destinationFolder)
        => CreateDatabaseStudioCopy(path, (db, tx) => Authenticate(db, tx, UsernameKey(developerUsername), developerPassword), destinationFolder);

    internal static string CreateDatabaseStudioCopy(string path,
        Func<SqliteConnection, SqliteTransaction, long?> authorize, string destinationFolder)
    {
        string folder = Path.GetFullPath(destinationFolder);
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("Select an existing local folder.");
        using var source = LocalDatabase.Open(path);
        using (var tx = source.BeginTransaction(deferred: false))
        {
            long? developer = authorize(source, tx);
            if (!developer.HasValue)
            {
                tx.Commit();
                throw new UnauthorizedAccessException("Developer authentication failed.");
            }
            using var audit = source.CreateCommand();
            audit.Transaction = tx;
            audit.CommandText = """
                INSERT INTO AuditEvents(ActorUserId,Action,Target,CreatedUtc,Summary)
                VALUES($actor,'StudioCopyRequested','Installation',$now,'Developer requested an isolated database copy');
                """;
            audit.Parameters.AddWithValue("$actor", developer.Value);
            audit.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            audit.ExecuteNonQuery();
            tx.Commit();
        }

        string copyFolder = Path.Combine(folder, "BusinessLite-Studio-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(copyFolder);
        string copyPath = Path.Combine(copyFolder, "sandbox.db");
        using (File.Open(copyPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        using var copy = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = copyPath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
            ForeignKeys = true,
            DefaultTimeout = 5
        }.ToString());
        copy.Open();
        source.BackupDatabase(copy);
        using var check = copy.CreateCommand();
        check.CommandText = "PRAGMA integrity_check;";
        if (!string.Equals(Convert.ToString(check.ExecuteScalar()), "ok", StringComparison.Ordinal))
            throw new InvalidOperationException("Snapshot integrity check failed.");
        check.CommandText = "PRAGMA foreign_key_check;";
        using var rows = check.ExecuteReader();
        if (rows.Read()) throw new InvalidOperationException("Snapshot foreign key check failed.");
        return copyPath;
    }
}
