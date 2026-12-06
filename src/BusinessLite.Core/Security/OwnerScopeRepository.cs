using BusinessLite.Core.Database;
using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Security;

// Reads current owner grants and business/location state within the caller's transaction.
internal static class OwnerScopeRepository
{
    internal static IReadOnlyList<OwnerBusinessPreview> ReadScopes(
        SqliteConnection db, SqliteTransaction tx, long owner, long? businessId, long? locationId,
        string? installationId, long? securityRevision)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = $"""
            SELECT i.InstallationId,u.Id,u.SecurityRevision,u.DisplayName,
                b.Id,b.Name,b.BusinessType,b.Currency,l.Id,l.Name,b.SettingsRevision,
                i.SetupComplete,b.SetupComplete,
                {ShopModuleColumns.SelectColumns("b.")}
            FROM BusinessUsers m
            JOIN Users u ON u.Id=m.UserId
            JOIN Businesses b ON b.Id=m.BusinessId
            JOIN Locations l ON l.BusinessId=b.Id
            JOIN InstallationSettings i ON i.Id=1
            WHERE m.UserId=$owner AND u.AccountType='Normal' AND u.Active=1
              AND m.Role='Owner' AND m.Active=1 AND b.Active=1 AND l.Active=1
              AND (l.IsDefault=1 OR b.MultiBranchEnabled=1)
              AND (m.AllLocations=1 OR EXISTS (
                    SELECT 1 FROM UserLocations ul
                    WHERE ul.UserId=m.UserId AND ul.BusinessId=m.BusinessId AND ul.LocationId=l.Id))
              AND ($installation IS NULL OR i.InstallationId=$installation)
              AND ($revision IS NULL OR u.SecurityRevision=$revision)
              AND ($business IS NULL OR b.Id=$business)
              AND ($location IS NULL OR l.Id=$location)
            ORDER BY b.Name,b.Id,l.IsDefault DESC,l.Name,l.Id;
            """;
        command.Parameters.AddWithValue("$owner", owner);
        command.Parameters.AddWithValue("$installation", (object?)installationId ?? DBNull.Value);
        command.Parameters.AddWithValue("$revision", (object?)securityRevision ?? DBNull.Value);
        command.Parameters.AddWithValue("$business", (object?)businessId ?? DBNull.Value);
        command.Parameters.AddWithValue("$location", (object?)locationId ?? DBNull.Value);
        var result = new List<OwnerBusinessPreview>();
        using (var row = command.ExecuteReader())
        {
            while (row.Read())
            {
                ShopModules modules = ShopModuleColumns.Read(row, 13);
                result.Add(new OwnerBusinessPreview(row.GetString(0), row.GetInt64(1),
                    row.GetInt64(2), row.GetString(3), row.GetInt64(4), row.GetString(5),
                    row.GetString(6), row.GetString(7), row.GetInt64(8), row.GetString(9),
                    row.GetInt64(10), modules, row.GetInt64(11) == 1, row.GetInt64(12) == 1));
            }
        }
        return result.AsReadOnly();
    }
}
