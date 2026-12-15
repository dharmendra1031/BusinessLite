using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Database;

// A single canonical schema comparison for backups and explicit upgrade preparation.
internal static class DatabaseSchemaContract
{
    // One nullable column, no new table or index. SQLite checks existing rows
    // when adding a CHECK constraint; old NULL values pass without a backfill.
    internal const string RoundOffColumnDdl = """
        ALTER TABLE Documents ADD COLUMN RoundOffPaise INTEGER
        CHECK(RoundOffPaise IS NULL OR (
            typeof(RoundOffPaise)='integer' AND typeof(TotalPaise)='integer'
            AND Currency='INR' AND TotalPaise+RoundOffPaise BETWEEN 0 AND 1000000000000
            AND (TotalPaise+RoundOffPaise)%100=0
            AND (
                (Type='Sale' AND RoundOffPaise BETWEEN -49 AND 50
                    AND RoundOffPaise=((TotalPaise+50)/100)*100-TotalPaise
                    AND (TotalPaise=0 OR TotalPaise+RoundOffPaise>0))
                OR (Type='SaleReturn' AND RoundOffPaise BETWEEN -99 AND 99)
            )
        ));
        """;

    internal static void Validate(SqliteConnection db, SqliteTransaction? transaction, int version)
    {
        if (version is not (9 or 10 or 11))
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
            if (version >= 10)
            {
                schema.CommandText = RoundOffColumnDdl;
                schema.ExecuteNonQuery();
            }
            if (version >= 11)
            {
                schema.CommandText = MasterImageSchemaMigration.ImageTableDdl;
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
