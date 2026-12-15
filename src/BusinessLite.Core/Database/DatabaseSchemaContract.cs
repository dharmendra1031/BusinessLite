using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Database;

// A single canonical schema comparison for backups and explicit upgrade preparation.
internal static class DatabaseSchemaContract
{
    internal const string RoundOffColumnDdl = "ALTER TABLE Documents ADD COLUMN RoundOffPaise INTEGER;";

    internal static void Validate(SqliteConnection db, SqliteTransaction? transaction, int version)
    {
        if (version is not (9 or 10))
            throw new InvalidDataException("Unsupported schema contract version.");
        using var expected = new SqliteConnection("Data Source=:memory:;Pooling=False");
        expected.Open();
        using (var schema = expected.CreateCommand())
        using (var resource = typeof(LocalDatabase).Assembly.GetManifestResourceStream("BusinessLite.Schema.sql")
            ?? throw new InvalidOperationException("Missing canonical schema."))
        using (var reader = new StreamReader(resource))
        {
            schema.CommandText = reader.ReadToEnd();
            schema.ExecuteNonQuery();
            // V10 canonical definition is produced by the same additive DDL as migration.
            if (version == 10)
            {
                schema.CommandText = RoundOffColumnDdl;
                schema.ExecuteNonQuery();
            }
        }
        const string ddl = "SELECT type,name,tbl_name,sql FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%' ORDER BY type,name;";
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = ddl;
        using var reference = expected.CreateCommand();
        reference.CommandText = ddl;
        using var referenceRows = reference.ExecuteReader();
        using var rows = command.ExecuteReader();
        while (referenceRows.Read())
        {
            if (!rows.Read()) throw new InvalidDataException("Backup schema mismatch.");
            for (int i = 0; i < 4; i++)
                if (!Equals(referenceRows.GetValue(i), rows.GetValue(i)))
                    throw new InvalidDataException("Backup schema mismatch.");
        }
        if (rows.Read()) throw new InvalidDataException("Backup schema mismatch.");
    }
}
