using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Database;

public static class LocalDatabase
{
    // Fresh installations start at V9; the first eligible cash posting upgrades atomically.
    public const int SchemaVersion = 9;
    internal const int RoundOffSchemaVersion = 10;
    internal const int LatestSchemaVersion = 11;
    private const int ApplicationId = 0x424C4954; // BLIT
    private static readonly string[] Tables =
    [
        "InstallationSettings", "Users", "Businesses", "Locations", "BusinessUsers",
        "UserLocations", "AuditEvents", "Units", "Categories", "Products",
        "BusinessProducts", "ProductUnits", "ProductCodes", "Parties", "Documents",
        "DocumentLines", "DocumentLinks", "DocumentLineLinks", "Payments", "PaymentAllocations",
        "StockBalances", "StockMovements", "CashRegisterSessions", "CashRegisterMovements",
        "NumberSequences", "ReceiptProfiles", "KhataEntries"
    ];

    // Only the explicitly authorized first-run setup may call this.
    // Never use Create as recovery for a missing or corrupt existing database.
    public static void Create(string path) => Create(path, null, null, null);

    internal static void CreateCommissioned(string path, string usernameKey, string displayName, string passwordHash)
        => Create(path, usernameKey, displayName, passwordHash);

    private static void Create(string path, string? usernameKey, string? displayName, string? passwordHash)
    {
        path = Path.GetFullPath(path);
        // Reserve the file without overwriting an existing installation.
        using (File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        // Leave a failed initialization on disk for diagnosis; no silent reset.
        using var connection = Connect(path);
        if (!string.Equals(Convert.ToString(Scalar(connection, "PRAGMA journal_mode=WAL;")),
            "wal", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("WAL unavailable.");
        using var transaction = connection.BeginTransaction(deferred: false);
        ApplySchema(connection, transaction);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO InstallationSettings(Id,InstallationId,CreatedUtc)
            VALUES(1,$id,$time);
            PRAGMA application_id=1112295764;
            PRAGMA user_version=9;
            """;
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString());
        command.Parameters.AddWithValue("$time", DateTimeOffset.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
        if (usernameKey is not null)
        {
            command.Parameters.Clear();
            command.CommandText = """
                INSERT INTO Users(UsernameKey,DisplayName,PasswordHash,AccountType)
                VALUES($username,$name,$hash,'Developer');
                INSERT INTO AuditEvents(ActorUserId,Action,Target,CreatedUtc,Summary)
                VALUES(last_insert_rowid(),'Commission','Installation',$time,'Developer provisioned');
                """;
            command.Parameters.AddWithValue("$username", usernameKey);
            command.Parameters.AddWithValue("$name", displayName!);
            command.Parameters.AddWithValue("$hash", passwordHash!);
            command.Parameters.AddWithValue("$time", DateTimeOffset.UtcNow.ToString("O"));
            command.ExecuteNonQuery();
        }
        transaction.Commit();
        Validate(connection);
    }

    private static void ApplySchema(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var resource = typeof(LocalDatabase).Assembly.GetManifestResourceStream("BusinessLite.Schema.sql")
            ?? throw new InvalidOperationException("Missing fresh database schema.");
        using var reader = new StreamReader(resource);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = reader.ReadToEnd();
        command.ExecuteNonQuery();
    }

    // Read-write only: opening an absent database must never create one.
    public static SqliteConnection Open(string path)
    {
        var connection = Connect(Path.GetFullPath(path));
        try
        {
            Validate(connection);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static SqliteConnection Connect(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWrite,
            ForeignKeys = true,
            Pooling = false,
            DefaultTimeout = 5
        }.ToString());
        try
        {
            connection.Open();
            Execute(connection, "PRAGMA synchronous=FULL;");
            if (Convert.ToInt64(Scalar(connection, "PRAGMA foreign_keys;")) != 1)
                throw new InvalidOperationException("Foreign key enforcement unavailable.");
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void Validate(SqliteConnection connection)
    {
        long version = Convert.ToInt64(Scalar(connection, "PRAGMA user_version;"));
        if (Convert.ToInt64(Scalar(connection, "PRAGMA application_id;")) != ApplicationId ||
            version is not (SchemaVersion or RoundOffSchemaVersion or LatestSchemaVersion))
            throw new InvalidOperationException("Unsupported database version. Recovery required.");
        if (!string.Equals(Convert.ToString(Scalar(connection, "PRAGMA journal_mode;")),
            "wal", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Unexpected journal mode.");
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_schema WHERE type='table' AND name NOT LIKE 'sqlite_%';";
        using (var rows = command.ExecuteReader())
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            while (rows.Read()) names.Add(rows.GetString(0));
            var required = version == LatestSchemaVersion ? Tables.Append("MasterImages") : Tables.AsEnumerable();
            if (!names.SetEquals(required))
                throw new InvalidOperationException("Unexpected database schema. Recovery required.");
        }
        long roundColumns = Convert.ToInt64(Scalar(connection,
            "SELECT COUNT(*) FROM pragma_table_info('Documents') WHERE name='RoundOffPaise' AND type='INTEGER';"));
        if (roundColumns != (version >= RoundOffSchemaVersion ? 1 : 0))
            throw new InvalidOperationException("Unexpected round-off schema. Recovery required.");
        if (Convert.ToInt64(Scalar(connection, "SELECT COUNT(*) FROM InstallationSettings WHERE Id=1;")) != 1)
            throw new InvalidOperationException("Installation identity missing.");
    }

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
