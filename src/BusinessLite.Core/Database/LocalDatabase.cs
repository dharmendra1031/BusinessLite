using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Database;

public static class LocalDatabase
{
    public const int SchemaVersion = 8;
    private const int ApplicationId = 0x424C4954; // BLIT
    private static readonly string[] Tables =
    [
        "InstallationSettings", "Users", "Businesses", "Locations", "BusinessUsers",
        "UserLocations", "AuditEvents", "Units", "Categories", "Products",
        "BusinessProducts", "ProductUnits", "ProductCodes", "Parties", "Documents",
        "DocumentLines", "DocumentLinks", "DocumentLineLinks", "Payments", "PaymentAllocations",
        "StockBalances", "StockMovements", "CashRegisterSessions", "CashRegisterMovements",
        "NumberSequences", "ReceiptProfiles"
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
        using var resource = typeof(LocalDatabase).Assembly.GetManifestResourceStream("BusinessLite.SchemaV1.sql")
            ?? throw new InvalidOperationException("Missing schema resource.");
        using var reader = new StreamReader(resource);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = reader.ReadToEnd();
        command.ExecuteNonQuery();
        using var transactionResource = typeof(LocalDatabase).Assembly.GetManifestResourceStream("BusinessLite.SchemaV2.sql")
            ?? throw new InvalidOperationException("Missing transaction schema resource.");
        using var transactionReader = new StreamReader(transactionResource);
        command.CommandText = transactionReader.ReadToEnd();
        command.ExecuteNonQuery();
        ApplyUnitSchema(connection, transaction);
        ApplyModuleSchema(connection, transaction);
        ApplyPartySchema(connection, transaction);
        ApplyCreditSchema(connection, transaction);
        ApplyKhataSchema(connection, transaction);
        command.CommandText = """
            INSERT INTO InstallationSettings(Id,InstallationId,CreatedUtc)
            VALUES(1,$id,$time);
            PRAGMA application_id=1112295764;
            PRAGMA user_version=8;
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

    // Explicit offline administrative copy only. Never upgrade or overwrite the source.
    // The caller must stop application use and choose a new destination path.
    public static void CreateUnitSchemaUpgradeCopy(string sourcePath, string destinationPath)
        => CreateSchemaUpgradeCopy(sourcePath, destinationPath);

    public static void CreateSchemaUpgradeCopy(string sourcePath, string destinationPath)
    {
        sourcePath = Path.GetFullPath(sourcePath);
        destinationPath = Path.GetFullPath(destinationPath);

        using var source = Connect(sourcePath);
        int version = Convert.ToInt32(Scalar(source, "PRAGMA user_version;"));
        if (version is not (3 or 4 or 5 or 6 or 7))
            throw new InvalidOperationException("Only schema V3 through V7 can be upgraded.");
        Validate(source, version);
        Execute(source, "PRAGMA query_only=ON;");

        // CreateNew refuses an existing destination, including the original database.
        using (File.Open(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        using var destination = Connect(destinationPath);
        source.BackupDatabase(destination);
        Execute(destination, "PRAGMA journal_mode=WAL;");
        Validate(destination, version);

        // SQLite parent-table rebuild with dependent foreign keys. Disable only on
        // this private copy connection and check every foreign key before commit.
        Execute(destination, "PRAGMA foreign_keys=OFF;");
        try
        {
            using var transaction = destination.BeginTransaction(deferred: false);
            if (version == 3)
                ApplyUnitSchema(destination, transaction);
            if (version < 5)
                ApplyModuleSchema(destination, transaction);
            if (version < 6)
                ApplyPartySchema(destination, transaction);
            if (version < 7)
                ApplyCreditSchema(destination, transaction);
            ApplyKhataSchema(destination, transaction);
            using var command = destination.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "PRAGMA foreign_key_check;";
            using (var rows = command.ExecuteReader())
            {
                if (rows.Read())
                    throw new InvalidOperationException("Unit schema upgrade violates foreign keys.");
            }
            command.CommandText = "PRAGMA user_version=8;";
            command.ExecuteNonQuery();
            transaction.Commit();
        }
        finally
        {
            Execute(destination, "PRAGMA foreign_keys=ON;");
        }

        Validate(destination);
        if (!string.Equals(Convert.ToString(Scalar(destination, "PRAGMA integrity_check;")),
                "ok", StringComparison.Ordinal))
            throw new InvalidOperationException("Upgraded copy failed integrity verification.");
    }

    private static void ApplyKhataSchema(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var resource = typeof(LocalDatabase).Assembly.GetManifestResourceStream("BusinessLite.SchemaV8.sql")
            ?? throw new InvalidOperationException("Missing khata schema resource.");
        using var reader = new StreamReader(resource);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = reader.ReadToEnd();
        command.ExecuteNonQuery();
    }

    private static void ApplyCreditSchema(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var resource = typeof(LocalDatabase).Assembly.GetManifestResourceStream("BusinessLite.SchemaV7.sql")
            ?? throw new InvalidOperationException("Missing credit schema resource.");
        using var reader = new StreamReader(resource);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = reader.ReadToEnd();
        command.ExecuteNonQuery();
    }

    private static void ApplyPartySchema(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var resource = typeof(LocalDatabase).Assembly.GetManifestResourceStream("BusinessLite.SchemaV6.sql")
            ?? throw new InvalidOperationException("Missing party schema resource.");
        using var reader = new StreamReader(resource);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = reader.ReadToEnd();
        command.ExecuteNonQuery();
    }

    private static void ApplyModuleSchema(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var resource = typeof(LocalDatabase).Assembly.GetManifestResourceStream("BusinessLite.SchemaV5.sql")
            ?? throw new InvalidOperationException("Missing module schema resource.");
        using var reader = new StreamReader(resource);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = reader.ReadToEnd();
        command.ExecuteNonQuery();
    }

    private static void ApplyUnitSchema(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var resource = typeof(LocalDatabase).Assembly.GetManifestResourceStream("BusinessLite.SchemaV4.sql")
            ?? throw new InvalidOperationException("Missing unit schema resource.");
        using var reader = new StreamReader(resource);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = reader.ReadToEnd();
        command.ExecuteNonQuery();

        // Reject previously inconsistent base identities instead of silently fixing them.
        command.CommandText = """
            SELECT EXISTS (
                SELECT 1 FROM BusinessProducts bp JOIN Products p ON p.Id=bp.ProductId
                WHERE NOT EXISTS (
                    SELECT 1 FROM ProductUnits pu WHERE pu.BusinessId=bp.BusinessId
                        AND pu.BusinessProductId=bp.Id AND pu.IsBase=1 AND pu.UnitId=p.BaseUnitId AND pu.Active=1)
                OR EXISTS (
                    SELECT 1 FROM ProductUnits pu WHERE pu.BusinessId=bp.BusinessId
                        AND pu.BusinessProductId=bp.Id AND pu.IsBase=0 AND pu.UnitId=p.BaseUnitId)
            );
            """;
        if (Convert.ToInt64(command.ExecuteScalar()) != 0)
            throw new InvalidOperationException("Existing product base units require reviewed correction.");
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

    private static void Validate(SqliteConnection connection, int expectedVersion = SchemaVersion)
    {
        if (Convert.ToInt64(Scalar(connection, "PRAGMA application_id;")) != ApplicationId ||
            Convert.ToInt64(Scalar(connection, "PRAGMA user_version;")) != expectedVersion)
            throw new InvalidOperationException("Unknown or unsupported database version. Recovery required.");
        if (!string.Equals(Convert.ToString(Scalar(connection, "PRAGMA journal_mode;")),
            "wal", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Unexpected journal mode.");
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_schema WHERE type='table' AND name NOT LIKE 'sqlite_%';";
        using (var rows = command.ExecuteReader())
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            while (rows.Read()) names.Add(rows.GetString(0));
            if (!names.SetEquals(expectedVersion >= 8 ? Tables.Append("KhataEntries") : Tables))
                throw new InvalidOperationException("Unexpected database schema. Recovery required.");
        }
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
