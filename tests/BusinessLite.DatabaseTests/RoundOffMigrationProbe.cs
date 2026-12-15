using BusinessLite.Core.Database;
using Microsoft.Data.Sqlite;

internal static class RoundOffMigrationProbe
{
    internal static void Run(SqliteConnection source, string candidatePath)
    {
        using var candidate = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = candidatePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            ForeignKeys = true
        }.ToString());
        candidate.Open();
        source.BackupDatabase(candidate);
        Require(Scalar(candidate, "PRAGMA user_version;") == 9, "Expected v9 snapshot");
        long documents = Scalar(candidate, "SELECT COUNT(*) FROM Documents;");
        long lines = Scalar(candidate, "SELECT COUNT(*) FROM DocumentLines;");
        long amounts = Scalar(candidate, "SELECT SUM(TotalPaise) FROM Documents;");
        long payments = Scalar(candidate, "SELECT SUM(AmountPaise) FROM Payments;");
        long objects = Scalar(candidate, "SELECT COUNT(*) FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%';");
        string before = ReadHistory(candidate);

        // A failure before commit must roll back both the DDL and the version marker.
        using (var tx = candidate.BeginTransaction(deferred: false))
        {
            RoundOffSchemaMigration.Apply(candidate, tx);
            tx.Rollback();
        }
        Require(Scalar(candidate, "PRAGMA user_version;") == 9 &&
            Scalar(candidate, "SELECT COUNT(*) FROM pragma_table_info('Documents') WHERE name='RoundOffPaise';") == 0,
            "Failed upgrade leaves v9 schema intact");
        Require(ReadHistory(candidate) == before, "Failed upgrade leaves history intact");

        using (var tx = candidate.BeginTransaction(deferred: false))
        {
            RoundOffSchemaMigration.Apply(candidate, tx);
            tx.Commit();
        }
        Require(Scalar(candidate, "PRAGMA user_version;") == 10, "Candidate upgrade version");
        using (var tx = candidate.BeginTransaction(deferred: false))
        {
            RoundOffSchemaMigration.Apply(candidate, tx);
            tx.Commit();
        }
        // A tampered schema must never be accepted solely because its version is correct.
        using (var tx = candidate.BeginTransaction(deferred: false))
        {
            using var command = candidate.CreateCommand();
            command.Transaction = tx;
            command.CommandText = "CREATE VIEW UnexpectedUpgradeView AS SELECT Id FROM Documents;";
            command.ExecuteNonQuery();
            bool rejected = false;
            try { RoundOffSchemaMigration.Apply(candidate, tx); }
            catch (InvalidDataException) { rejected = true; }
            Require(rejected, "Changed schema rejected");
            tx.Rollback();
        }
        Require(Scalar(candidate, "SELECT COUNT(*) FROM pragma_table_info('Documents') WHERE name='RoundOffPaise' AND type='INTEGER';") == 1,
            "One nullable integer column");
        Require(Scalar(candidate, "SELECT COUNT(*) FROM Documents WHERE RoundOffPaise IS NOT NULL;") == 0,
            "No backfill or recalculation");
        Require(Scalar(candidate, "SELECT COUNT(*) FROM Documents;") == documents &&
            Scalar(candidate, "SELECT COUNT(*) FROM DocumentLines;") == lines &&
            Scalar(candidate, "SELECT SUM(TotalPaise) FROM Documents;") == amounts &&
            Scalar(candidate, "SELECT SUM(AmountPaise) FROM Payments;") == payments &&
            Scalar(candidate, "SELECT COUNT(*) FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%';") == objects &&
            ReadHistory(candidate) == before, "Existing invoice, payment and schema object counts preserved");
        using (var command = candidate.CreateCommand())
        {
            command.CommandText = "PRAGMA integrity_check;";
            Require((string?)command.ExecuteScalar() == "ok", "Upgraded database integrity");
            command.CommandText = "PRAGMA foreign_key_check;";
            Require(command.ExecuteScalar() is null, "Upgraded database foreign keys");
        }
        Require(Scalar(source, "PRAGMA user_version;") == 9 &&
            Scalar(source, "SELECT COUNT(*) FROM pragma_table_info('Documents') WHERE name='RoundOffPaise';") == 0,
            "Source database remains unchanged");
        Console.WriteLine("FINANCIAL migration_probe=v9_to_v10; history_preserved=true; rollback=true; additional_tables=0");
    }

    private static long Scalar(SqliteConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static string ReadHistory(SqliteConnection db)
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT Id,BusinessId,Number,SubtotalPaise,DiscountPaise,TotalPaise,RequestKey,RequestHash
            FROM Documents ORDER BY Id;
            """;
        using var rows = command.ExecuteReader();
        var history = new System.Text.StringBuilder();
        while (rows.Read())
        {
            for (int i = 0; i < rows.FieldCount; i++)
                history.Append(rows.GetValue(i)).Append('|');
            history.AppendLine();
        }
        return history.ToString();
    }

    private static void Require(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
    }
}
