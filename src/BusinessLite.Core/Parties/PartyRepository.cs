using System.Net.Mail;
using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Parties;

public enum PartyTradingRole { None, Customer, Supplier, Both }

public sealed record PartyDraft(string Name, PartyTradingRole TradingRole, string? Phone = null,
    string? Email = null, string? Address = null, bool Active = true);

public sealed record PartyContact(long Id, string PublicId, string Name, PartyTradingRole TradingRole,
    string? Phone, string? Email, string? Address, bool Active, bool IsOwner, bool LinkedOwner, long Revision, long CreditLimitPaise = 0);

internal static class PartyRepository
{
    internal static IReadOnlyList<PartyContact> Search(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, string search, bool includeInactive, int limit, int offset = 0, bool customersOnly = false, bool suppliersOnly = false)
    {
        string term = (search ?? "").Trim();
        if (term.Length > 100 || limit is < 1 or > 200 || offset is < 0 or > 10_000_000)
            throw new ArgumentException("Invalid contact search or limit.");
        string pattern = "%" + term.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%";
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT p.Id,p.PublicId,p.Name,p.Role,p.Phone,p.Email,p.Address,p.Active,
                EXISTS(SELECT 1 FROM BusinessUsers m JOIN Users u ON u.Id=m.UserId
                    WHERE m.BusinessId=p.BusinessId AND m.UserId=p.OwnerUserId
                        AND m.Role='Owner' AND m.Active=1 AND u.Active=1 AND u.AccountType='Normal'),
                p.OwnerUserId IS NOT NULL,p.Revision,p.CreditLimitPaise
            FROM Parties p WHERE p.BusinessId=$b AND ($inactive=1 OR p.Active=1)
                AND (p.OwnerUserId IS NOT NULL OR
                    ($customer=1 AND p.Role IN ('Customer','Both')) OR
                    ($supplier=1 AND p.Role IN ('Supplier','Both')))
                AND ($customersOnly=0 OR ($customer=1 AND p.Active=1 AND p.Role IN ('Customer','Both')))
                AND ($suppliersOnly=0 OR ($supplier=1 AND p.Active=1 AND p.Role IN ('Supplier','Both')))
                AND (p.Name LIKE $q ESCAPE '!' OR p.Phone LIKE $q ESCAPE '!' OR p.Email LIKE $q ESCAPE '!')
            ORDER BY p.Name COLLATE NOCASE,p.Id LIMIT $limit OFFSET $offset;
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$inactive", includeInactive ? 1 : 0);
        cmd.Parameters.AddWithValue("$customer", scope.Modules.HasFlag(ShopModules.Customer) ? 1 : 0);
        cmd.Parameters.AddWithValue("$supplier", scope.Modules.HasFlag(ShopModules.Supplier) ? 1 : 0);
        cmd.Parameters.AddWithValue("$q", pattern);
        cmd.Parameters.AddWithValue("$limit", limit);
        cmd.Parameters.AddWithValue("$offset", offset);
        cmd.Parameters.AddWithValue("$customersOnly", customersOnly ? 1 : 0);
        cmd.Parameters.AddWithValue("$suppliersOnly", suppliersOnly ? 1 : 0);
        using var row = cmd.ExecuteReader();
        var result = new List<PartyContact>();
        while (row.Read())
        {
            string? NullableText(int column) => row.IsDBNull(column) ? null : row.GetString(column);
            string role = row.GetString(3);
            result.Add(new(row.GetInt64(0), row.GetString(1), row.GetString(2),
                role == "Owner" ? PartyTradingRole.None : Enum.Parse<PartyTradingRole>(role),
                NullableText(4), NullableText(5), NullableText(6), row.GetInt64(7) == 1,
                row.GetInt64(8) == 1, row.GetInt64(9) == 1, row.GetInt64(10), row.GetInt64(11)));
        }
        return result.AsReadOnly();
    }

    internal static long Save(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope,
        long? id, long? expectedRevision, PartyDraft input)
    {
        ArgumentNullException.ThrowIfNull(input);
        string name = (input.Name ?? "").Trim();
        string? phone = Clean(input.Phone, 25);
        string? email = Clean(input.Email, 160);
        string? address = Clean(input.Address, 300);
        if (name.Length is < 1 or > 200 || !Enum.IsDefined(input.TradingRole) ||
            (email is not null && (!MailAddress.TryCreate(email, out var parsed) ||
                !string.Equals(parsed.Address, email, StringComparison.OrdinalIgnoreCase))))
            throw new ArgumentException("Enter a valid contact name and email.");
        bool customer = input.TradingRole is PartyTradingRole.Customer or PartyTradingRole.Both;
        bool supplier = input.TradingRole is PartyTradingRole.Supplier or PartyTradingRole.Both;
        if ((customer && !scope.Modules.HasFlag(ShopModules.Customer)) ||
            (supplier && !scope.Modules.HasFlag(ShopModules.Supplier)))
            throw new ArgumentException("Requested contact module is disabled.");
        if (supplier && phone is null && email is null)
            throw new ArgumentException("Enter a supplier phone or email.");

        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        void Set(string sql, params (string Name, object? Value)[] args)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = sql;
            foreach (var (key, value) in args)
                cmd.Parameters.AddWithValue(key, value ?? DBNull.Value);
        }
        bool ownerLinked = false;
        if (id.HasValue)
        {
            Set("SELECT OwnerUserId,Revision,Role FROM Parties WHERE BusinessId=$b AND Id=$id;",
                ("$b", scope.BusinessId), ("$id", id));
            string previousRole;
            using (var row = cmd.ExecuteReader())
            {
                if (!row.Read() || row.GetInt64(1) != expectedRevision)
                    throw new InvalidOperationException("Contact changed or is unavailable.");
                ownerLinked = !row.IsDBNull(0);
                previousRole = row.GetString(2);
            }
            bool removesCustomer = (previousRole is "Customer" or "Both") && !customer;
            bool removesSupplier = (previousRole is "Supplier" or "Both") && !supplier;
            if (!input.Active || removesCustomer || removesSupplier)
            {
                Set("""
                    SELECT EXISTS(SELECT 1 FROM Documents WHERE BusinessId=$b AND PartyId=$id)
                        OR EXISTS(SELECT 1 FROM Payments WHERE BusinessId=$b AND PartyId=$id)
                        OR EXISTS(SELECT 1 FROM KhataEntries WHERE BusinessId=$b AND PartyId=$id);
                    """, ("$b", scope.BusinessId), ("$id", id));
                if (Convert.ToInt64(cmd.ExecuteScalar()) != 0)
                    throw new ArgumentException("A contact with financial history cannot be disabled or lose a trading role.");
            }
        }
        if ((!ownerLinked && !customer && !supplier) || (ownerLinked && !input.Active))
            throw new ArgumentException("Choose a trading role; owner contacts cannot be disabled here.");
        if (supplier)
        {
            Set("""
                SELECT EXISTS(SELECT 1 FROM Parties WHERE BusinessId=$b AND Role IN ('Supplier','Both')
                    AND Name=$name COLLATE NOCASE AND ($id IS NULL OR Id<>$id));
                """, ("$b", scope.BusinessId), ("$name", name), ("$id", id));
            if (Convert.ToInt64(cmd.ExecuteScalar()) != 0)
                throw new ArgumentException("Supplier name already exists. Review the existing contact.");
        }
        string role = input.TradingRole == PartyTradingRole.None ? "Owner" : input.TradingRole.ToString();
        if (id.HasValue)
        {
            Set("""
                UPDATE Parties SET Name=$name,Phone=$phone,Email=$email,Address=$address,Role=$role,
                    Active=$active,Revision=Revision+1 WHERE BusinessId=$b AND Id=$id AND Revision=$revision;
                """, ("$name", name), ("$phone", phone), ("$email", email), ("$address", address),
                ("$role", role), ("$active", input.Active ? 1 : 0), ("$b", scope.BusinessId),
                ("$id", id), ("$revision", expectedRevision));
            if (cmd.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("Contact changed; refresh before saving.");
        }
        else
        {
            Set("""
                INSERT INTO Parties(BusinessId,Name,Phone,Email,Address,Role,Active)
                VALUES($b,$name,$phone,$email,$address,$role,$active) RETURNING Id;
                """, ("$b", scope.BusinessId), ("$name", name), ("$phone", phone), ("$email", email),
                ("$address", address), ("$role", role), ("$active", input.Active ? 1 : 0));
            id = Convert.ToInt64(cmd.ExecuteScalar());
        }
        Set("""
            INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
            VALUES($b,$actor,'StageParty','Party',$utc,$summary);
            """, ("$b", scope.BusinessId), ("$actor", scope.OwnerId), ("$utc", DateTimeOffset.UtcNow.ToString("O")),
            ("$summary", "Contact #" + id + "; trading role " + role));
        cmd.ExecuteNonQuery();
        return id.Value;
    }

    private static string? Clean(string? input, int max)
    {
        string? value = string.IsNullOrWhiteSpace(input) ? null : input.Trim();
        if (value?.Length > max)
            throw new ArgumentException("Contact field is too long.");
        return value;
    }
}
