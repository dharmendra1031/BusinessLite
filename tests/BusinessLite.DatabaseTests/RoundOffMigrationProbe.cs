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
        ValidateRoundOffConstraints(candidate);
        Require(Scalar(source, "PRAGMA user_version;") == 9 &&
            Scalar(source, "SELECT COUNT(*) FROM pragma_table_info('Documents') WHERE name='RoundOffPaise';") == 0,
            "Source database remains unchanged");
        Console.WriteLine("FINANCIAL migration_probe=v9_to_v10; history_preserved=true; rollback=true; additional_tables=0");
    }

    // Draft-only fixtures in a rolled-back transaction: test actual SQLite CHECK
    // constraints, not just the C# rounding helper. No historical rows are changed.
    private static void ValidateRoundOffConstraints(SqliteConnection db)
    {
        using var tx = db.BeginTransaction(deferred: false);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO Documents(BusinessId,LocationId,Type,State,Series,Currency,
                BusinessDate,CreatedUtc,ActorUserId,SubtotalPaise,DiscountPaise,TotalPaise,RoundOffPaise)
            SELECT BusinessId,LocationId,$type,'Draft',Series,$currency,
                BusinessDate,CreatedUtc,ActorUserId,$total,0,$total,$adjustment
            FROM Documents WHERE Id=1;
            """;
        var type = cmd.Parameters.AddWithValue("$type", "Sale");
        var currency = cmd.Parameters.AddWithValue("$currency", "INR");
        var total = cmd.Parameters.AddWithValue("$total", 3320L);
        var adjustment = cmd.Parameters.AddWithValue("$adjustment", 0L);

        void TryInsert(string kind, string code, long net, object? roundOff, bool valid)
        {
            type.Value = kind;
            currency.Value = code;
            total.Value = net;
            adjustment.Value = roundOff ?? DBNull.Value;
            bool accepted;
            try { accepted = cmd.ExecuteNonQuery() == 1; }
            // SQLite STRICT tables reject fractional values before the CHECK is evaluated.
            catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == 275 ||
                (ex.SqliteExtendedErrorCode == 3091 && roundOff is double))
            { accepted = false; }
            Require(accepted == valid, $"Round-off CHECK: {kind}, {code}, {net}, {roundOff}, expected {valid}");
        }

        // Check every paise remainder against the actual SQL constraint.
        for (long remainder = 0; remainder < 100; remainder++)
        {
            long net = 3300 + remainder;
            long correct = ((net + 50) / 100) * 100 - net;
            TryInsert("Sale", "INR", net, correct, true);
            TryInsert("Sale", "INR", net, correct + 1, false);
        }
        TryInsert("Sale", "INR", 3320, null, true); // exact/legacy
        TryInsert("Sale", "INR", 3300, 0L, true); // rounded policy marker
        TryInsert("Sale", "INR", 49, -49L, false);
        TryInsert("Sale", "INR", 50, 50L, true);
        TryInsert("Sale", "INR", 0, 0L, true);
        TryInsert("Sale", "INR", 1_000_000_000_000, 0L, true);
        TryInsert("Sale", "INR", 3320, -20.5, false);
        TryInsert("Sale", "USD", 3320, -20L, false);
        TryInsert("PurchaseInvoice", "INR", 3320, -20L, false);
        TryInsert("SaleReturn", "INR", 1660, 40L, true);
        TryInsert("SaleReturn", "INR", 1660, -60L, true);
        TryInsert("SaleReturn", "INR", 20, -20L, true);
        TryInsert("SaleReturn", "INR", 20, 180L, false);
        TryInsert("SaleReturn", "INR", 20, -120L, false);

        tx.Rollback();
        Console.WriteLine("FINANCIAL roundoff_database_constraints=verified");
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
