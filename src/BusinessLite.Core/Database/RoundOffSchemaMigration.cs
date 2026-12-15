using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Database;

// Explicit upgrade step, not called by Open or startup. Caller owns the immediate
// transaction on a verified disposable/staged database. Do not enable V10 posting
// until all payable, backup and restore contracts are integrated.
internal static class RoundOffSchemaMigration
{
    internal static void Apply(SqliteConnection db, SqliteTransaction transaction)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        long Read(string sql)
        {
            command.CommandText = sql;
            return Convert.ToInt64(command.ExecuteScalar());
        }

        if (Read("PRAGMA application_id;") != 0x424C4954 ||
            Read("PRAGMA foreign_keys;") != 1)
            throw new InvalidDataException("Unsupported database identity or disabled foreign keys.");
        long version = Read("PRAGMA user_version;");
        if (version is not (9 or 10 or 11))
            throw new InvalidDataException("Unsupported database upgrade version.");
        DatabaseSchemaContract.Validate(db, transaction, (int)version);
        if (Read("SELECT COUNT(*) FROM InstallationSettings WHERE Id=1;") != 1)
            throw new InvalidDataException("Installation identity missing.");

        // Repeating an already applied step only validates; it never rewrites documents.
        if (version >= 10) return;
        command.CommandText = DatabaseSchemaContract.RoundOffColumnDdl;
        command.ExecuteNonQuery();
        DatabaseSchemaContract.Validate(db, transaction, 10);
        command.CommandText = "PRAGMA user_version=10;";
        command.ExecuteNonQuery();
    }
}
