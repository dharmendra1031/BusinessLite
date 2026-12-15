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
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT p.Id,p.Name,COALESCE(p.Phone,'')
            FROM Parties p WHERE p.BusinessId=$b AND
                (EXISTS(SELECT 1 FROM Documents d WHERE d.BusinessId=p.BusinessId AND d.LocationId=$l
                    AND d.PartyId=p.Id AND d.State='Posted' AND d.Type IN ('Sale','PurchaseInvoice'))
                OR EXISTS(SELECT 1 FROM KhataEntries k WHERE k.BusinessId=p.BusinessId AND k.LocationId=$l AND k.PartyId=p.Id))
            ORDER BY p.Name,p.Id;
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$l", scope.LocationId);
        var parties = new List<(long Id, string Name, string Phone)>();
        using (var row = cmd.ExecuteReader())
            while (row.Read())
                parties.Add((row.GetInt64(0), row.GetString(1), row.GetString(2)));
        var result = new List<OutstandingReportRow>();
        foreach (var party in parties)
        {
            var invoices = PartyLedgerService.ReadInvoices(db, tx, scope, party.Id, null);
            long receivable = invoices.Where(x => x.Type == "Sale").Sum(x => x.Balance.OutstandingPaise);
            long payable = invoices.Where(x => x.Type == "PurchaseInvoice").Sum(x => x.Balance.OutstandingPaise);
            long khata = KhataService.Read(db, tx, scope, party.Id).Sum(x => x.Outstanding);
            if (receivable != 0 || payable != 0 || khata != 0)
                result.Add(new(party.Id, party.Name, party.Phone, receivable, khata, payable));
        }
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
