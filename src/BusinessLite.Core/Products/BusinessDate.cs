using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Products;

// Windows stores the original zone identifier; modern tzdata uses Asia/Kolkata
// and may omit the legacy Asia/Calcutta alias. Do not silently use UTC or PC local time.
internal static class BusinessDate
{
    internal static string ReadTimeZone(SqliteConnection db, SqliteTransaction tx, long businessId)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT TimeZoneId FROM Businesses WHERE Id=$b;";
        command.Parameters.AddWithValue("$b", businessId);
        return (string)(command.ExecuteScalar() ?? throw new InvalidOperationException("Business timezone unavailable."));
    }

    internal static DateOnly FromUtc(DateTime utc, string zoneId)
    {
        if (utc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Business date requires a UTC timestamp.", nameof(utc));
        string canonical = zoneId is "India Standard Time" or "Asia/Calcutta" or "Asia/Kolkata"
            ? (OperatingSystem.IsWindows() ? "India Standard Time" : "Asia/Kolkata")
            : zoneId;
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(canonical, out var zone))
            throw new TimeZoneNotFoundException("Configured business timezone is unavailable: " + canonical);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, zone));
    }
}
