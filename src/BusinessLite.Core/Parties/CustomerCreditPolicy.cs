using System.Globalization;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Parties;

// Called only inside the writer's immediate transaction. Credit is a business-wide
// limit, not a location balance. Payables never offset the customer credit limit.
internal static class CustomerCreditPolicy
{
    internal static void Validate(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope,
        long? partyId, long outstanding, DateOnly today, DateOnly dueDate)
    {
        if (!scope.Modules.HasFlag(ShopModules.Customer) || !scope.Modules.HasFlag(ShopModules.CustomerCredit) ||
            partyId is null || outstanding <= 0)
            throw new InvalidOperationException("Credit requires an active named customer, enabled credit and positive outstanding.");
        if (dueDate < today || dueDate > today.AddDays(365))
            throw new ArgumentException("Credit due date must be within the next 365 days.");
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT CreditLimitPaise FROM Parties WHERE BusinessId=$b AND Id=$p
                AND Active=1 AND Role IN ('Customer','Both');
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$p", partyId.Value);
        long limit = Convert.ToInt64(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Customer unavailable."));
        long existing = 0;
        foreach (var invoice in PartyLedgerService.ReadInvoices(db, tx, scope, partyId.Value, null, allLocations: true, salesOnly: true))
        {
            long balance = invoice.Balance.OutstandingPaise;
            if (balance == 0) continue;
            if (!DateOnly.TryParseExact(invoice.CreditDueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var due) || due < today)
                throw new InvalidOperationException("Resolve overdue or unclassified customer debt before extending credit.");
            existing = checked(existing + balance);
        }
        foreach (var debt in KhataService.Read(db, tx, scope, partyId.Value, allLocations: true))
        {
            if (debt.Outstanding == 0) continue;
            if (!DateOnly.TryParseExact(debt.DueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var due) || due < today)
                throw new InvalidOperationException("Resolve overdue or unclassified customer debt before extending credit.");
            existing = checked(existing + debt.Outstanding);
        }
        if (limit <= 0 || existing > limit || outstanding > limit - existing)
            throw new InvalidOperationException("Customer credit limit exceeded.");
    }

    internal static long SetLimit(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope,
        long partyId, long expectedRevision, long limit, string reason)
    {
        reason = (reason ?? "").Trim();
        if (!scope.Modules.HasFlag(ShopModules.CustomerCredit) ||
            limit is < 0 or > QuantityConversion.MaximumLinePaise || reason.Length is < 10 or > 200 ||
            partyId <= 0 || expectedRevision < 0)
            throw new ArgumentException("Enable customer credit and provide a valid limit and change reason.");
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT CreditLimitPaise FROM Parties WHERE BusinessId=$b AND Id=$p AND Revision=$revision
                AND Active=1 AND Role IN ('Customer','Both');
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$p", partyId);
        cmd.Parameters.AddWithValue("$revision", expectedRevision);
        long old = Convert.ToInt64(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Customer changed or unavailable."));
        cmd.CommandText = """
            UPDATE Parties SET CreditLimitPaise=$limit,Revision=Revision+1
            WHERE BusinessId=$b AND Id=$p AND Revision=$revision;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);
        if (cmd.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("Customer changed.");
        cmd.Parameters.Clear();
        cmd.CommandText = """
            INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
            VALUES($b,$actor,'StageCreditLimit','Party',$utc,$summary);
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$actor", scope.OwnerId);
        cmd.Parameters.AddWithValue("$utc", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$summary", $"Party #{partyId}; {old} -> {limit} minor units; {reason}");
        cmd.ExecuteNonQuery();
        return checked(expectedRevision + 1);
    }
}
