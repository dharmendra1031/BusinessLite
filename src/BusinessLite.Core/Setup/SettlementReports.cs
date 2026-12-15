using System.Globalization;
using BusinessLite.Core.Parties;
using BusinessLite.Core.Products;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

internal sealed record OutstandingReportRow(long PartyId, string Name, string Phone, long InvoiceDue, long KhataDue, long SupplierDue)
{
    public long Receivable => checked(InvoiceDue + KhataDue);
}

internal sealed record ClosingReportRow(long Id, DateTimeOffset Opened, DateTimeOffset Closed, DateOnly Day,
    long Opening, long CashIn, long CashOut, long Expected, long Counted)
{
    public long Difference => Counted - Expected;
}

internal static class SettlementReports
{
    internal static IReadOnlyList<OutstandingReportRow> ReadOutstanding(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope)
    {
        // Stream validated invoice and Khata balances once per location. Memory
        // is proportional to parties with a balance, not historical invoice count.
        var balances = new Dictionary<long, (long Invoice, long Khata, long Supplier)>();
        PartyLedgerService.VisitInvoices(db, tx, scope, null, null, (party, invoice) =>
        {
            long due = invoice.Balance.OutstandingPaise;
            if (due == 0) return;
            var total = balances.GetValueOrDefault(party);
            balances[party] = invoice.Type == "Sale"
                ? (checked(total.Invoice + due), total.Khata, total.Supplier)
                : (total.Invoice, total.Khata, checked(total.Supplier + due));
        });
        KhataService.VisitDebts(db, tx, scope, null, (party, debt) =>
        {
            if (debt.Outstanding == 0) return;
            var total = balances.GetValueOrDefault(party);
            balances[party] = (total.Invoice, checked(total.Khata + debt.Outstanding), total.Supplier);
        });
        if (balances.Count == 0) return Array.Empty<OutstandingReportRow>();

        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT Id,Name,COALESCE(Phone,'')
            FROM Parties WHERE BusinessId=$b ORDER BY Name,Id;
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        var result = new List<OutstandingReportRow>();
        using var row = cmd.ExecuteReader();
        while (row.Read())
        {
            long party = row.GetInt64(0);
            if (balances.Remove(party, out var total))
                result.Add(new(party, row.GetString(1), row.GetString(2), total.Invoice, total.Khata, total.Supplier));
        }
        if (balances.Count != 0)
            throw new InvalidOperationException("Outstanding party identity requires reconciliation.");
        return result.AsReadOnly();
    }

    internal static IReadOnlyList<ClosingReportRow> ReadClosings(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, string zone, DateOnly from, DateOnly to)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT s.Id,s.OpenedUtc,s.ClosedUtc,s.OpeningPaise,
                COALESCE(SUM(CASE WHEN m.DeltaPaise>0 THEN m.DeltaPaise ELSE 0 END),0),
                COALESCE(SUM(CASE WHEN m.DeltaPaise<0 THEN -m.DeltaPaise ELSE 0 END),0),
                s.ExpectedPaise,s.PhysicalPaise,
                MAX(CASE WHEN m.Kind='Payment' AND
                    (p.Id IS NULL OR p.Currency<>$currency OR p.Method<>'Cash' OR p.ActorUserId<>m.ActorUserId OR
                    p.CreatedUtc<>m.CreatedUtc OR m.DeltaPaise<>CASE WHEN p.Direction='IN' THEN p.AmountPaise ELSE -p.AmountPaise END)
                    THEN 1 ELSE 0 END)
            FROM CashRegisterSessions s
            LEFT JOIN CashRegisterMovements m ON m.BusinessId=s.BusinessId AND m.LocationId=s.LocationId AND m.SessionId=s.Id
            LEFT JOIN Payments p ON p.BusinessId=m.BusinessId AND p.LocationId=m.LocationId AND p.Id=m.PaymentId
            WHERE s.BusinessId=$b AND s.LocationId=$l AND s.RegisterCode='MAIN' AND s.State='Closed'
                AND s.ClosedUtc >= $start AND s.ClosedUtc < $end
            GROUP BY s.Id ORDER BY s.ClosedUtc,s.Id;
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$l", scope.LocationId);
        cmd.Parameters.AddWithValue("$currency", scope.Currency);
        cmd.Parameters.AddWithValue("$start", from.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$end", to.AddDays(2).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        using var row = cmd.ExecuteReader();
        var result = new List<ClosingReportRow>();
        while (row.Read())
        {
            var opened = DateTimeOffset.Parse(row.GetString(1), CultureInfo.InvariantCulture);
            var closed = DateTimeOffset.Parse(row.GetString(2), CultureInfo.InvariantCulture);
            var day = BusinessDate.FromUtc(closed.UtcDateTime, zone);
            if (day < from || day > to) continue;
            var entry = new ClosingReportRow(row.GetInt64(0), opened, closed, day,
                row.GetInt64(3), row.GetInt64(4), row.GetInt64(5), row.GetInt64(6), row.GetInt64(7));
            if (row.GetInt64(8) != 0 || closed < opened || entry.Expected is < 0 or > CashRegisterPosting.Maximum ||
                entry.Expected != checked(entry.Opening + entry.CashIn - entry.CashOut))
                throw new InvalidOperationException("Cash closing history requires reconciliation.");
            result.Add(entry);
        }
        return result.AsReadOnly();
    }
}
