using BusinessLite.Core.Database;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Security;

// Credential verification and persistent failed-attempt throttling.
// The caller owns the transaction, including committing denied attempts.
internal static class CredentialAuthenticator
{
    internal static long? Authenticate(SqliteConnection db, SqliteTransaction tx, string key, string password, string accountType = "Developer")
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            SELECT Id,PasswordHash,FailedAttempts,LockedUntilUtc FROM Users
            WHERE UsernameKey=$key AND AccountType=$accountType AND Active=1;
            """;
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$accountType", accountType);
        long id;
        string hash;
        int attempts;
        string? lockedUntil;
        using (var row = command.ExecuteReader())
        {
            if (!row.Read()) return null;
            id = row.GetInt64(0);
            hash = row.GetString(1);
            attempts = row.GetInt32(2);
            lockedUntil = row.IsDBNull(3) ? null : row.GetString(3);
        }
        var now = DateTimeOffset.UtcNow;
        if (lockedUntil is not null)
        {
            if (!DateTimeOffset.TryParse(lockedUntil, out var until) || until > now) return null;
            attempts = 0;
        }
        bool valid = Passwords.Verify(password, hash);
        attempts = valid ? 0 : Math.Min(5, attempts + 1);
        command.Parameters.Clear();
        command.CommandText = """
            UPDATE Users SET FailedAttempts=$attempts,LockedUntilUtc=$until WHERE Id=$id;
            """;
        command.Parameters.AddWithValue("$attempts", attempts);
        command.Parameters.AddWithValue("$until", attempts == 5 ? (object)now.AddSeconds(60).ToString("O") : DBNull.Value);
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
        return valid ? id : null;
    }

    internal static string UsernameKey(string username)
    {
        string result = username.Trim();
        if (result.Length == 0 || result.Length > 128)
            throw new ArgumentException("Invalid required value.");
        return result.ToUpperInvariant();
    }
}
