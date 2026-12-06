using BusinessLite.Core.Database;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

// Shared installation master: only the developer may register a custom package.
// Owners configure product-specific factors, never global definitions.
internal static class StagedUnitMaster
{
    internal static IReadOnlyList<StandardUnit> ReadAvailable(SqliteConnection db, SqliteTransaction tx)
    {
        var result = OwnerPreviewSession.StandardUnits.ToList();
        var codes = result.Select(unit => unit.Code).ToHashSet(StringComparer.Ordinal);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT Code,Name FROM Units
            WHERE Active=1 AND Dimension='Package' AND TicksPerUnit=1
            ORDER BY Code;
            """;
        using var rows = cmd.ExecuteReader();
        while (rows.Read())
        {
            string code = rows.GetString(0);
            if (codes.Add(code))
                result.Add(new StandardUnit(code, rows.GetString(1), "Package", 1));
        }
        return result.AsReadOnly();
    }
}

public static partial class DeveloperSetup
{
    public static long RegisterStagedPackageUnit(string path, string developerUsername,
        string developerPassword, string code, string name)
    {
        string key = (code ?? "").Trim().ToUpperInvariant();
        string displayName = (name ?? "").Trim();
        if (key.Length is < 1 or > 20 || key[0] is < 'A' or > 'Z' ||
            key.Any(c => !(c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_')))
            throw new ArgumentException("Use a 1–20 character unit code starting with a letter.");
        if (displayName.Length is < 1 or > 100)
            throw new ArgumentException("Enter a unit name (1–100 characters).");
        if (OwnerPreviewSession.StandardUnits.Any(unit => unit.Code == key))
            throw new ArgumentException("Standard unit codes are reserved.");

        using var db = LocalDatabase.Open(path);
        using var tx = db.BeginTransaction(deferred: false);
        long? developer = Authenticate(db, tx, UsernameKey(developerUsername), developerPassword);
        if (!developer.HasValue)
        {
            tx.Commit();
            throw new UnauthorizedAccessException("Developer authentication failed.");
        }
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT EXISTS(SELECT 1 FROM InstallationSettings WHERE SetupComplete=1)
                OR EXISTS(SELECT 1 FROM Businesses WHERE SetupComplete=1)
                OR EXISTS(SELECT 1 FROM Documents)
                OR EXISTS(SELECT 1 FROM Payments);
            """;
        if (Convert.ToInt64(cmd.ExecuteScalar()) != 0)
            throw new InvalidOperationException("Shared unit staging is unavailable after setup or transactions.");

        cmd.CommandText = """
            INSERT INTO Units(Code,Name,Dimension,TicksPerUnit)
            VALUES($code,$name,'Package',1) RETURNING Id;
            """;
        cmd.Parameters.AddWithValue("$code", key);
        cmd.Parameters.AddWithValue("$name", displayName);
        long id = Convert.ToInt64(cmd.ExecuteScalar());
        cmd.Parameters.Clear();
        cmd.CommandText = """
            INSERT INTO AuditEvents(ActorUserId,Action,Target,CreatedUtc,Summary)
            VALUES($actor,'StagePackageUnit','Unit',$now,$summary);
            """;
        cmd.Parameters.AddWithValue("$actor", developer.Value);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$summary", "Unit #" + id + " " + key);
        cmd.ExecuteNonQuery();
        tx.Commit();
        return id;
    }
}
