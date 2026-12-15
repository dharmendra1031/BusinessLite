using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Database;

// Select the financial SQL contract once per transaction, never per result row.
internal static class DocumentPayable
{
    internal static bool HasRoundOff(SqliteConnection db, SqliteTransaction tx)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt64(command.ExecuteScalar()) switch
        {
            9 => false,
            10 or 11 => true,
            _ => throw new InvalidOperationException("Unsupported financial schema.")
        };
    }

    internal static string Sql(string alias, bool v10) => v10
        ? "(" + alias + ".TotalPaise+COALESCE(" + alias + ".RoundOffPaise,0))"
        : alias + ".TotalPaise";
}
