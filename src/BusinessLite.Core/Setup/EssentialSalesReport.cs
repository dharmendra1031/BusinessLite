using System.Globalization;
using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using BusinessLite.Core.Security;

namespace BusinessLite.Core.Setup;

internal sealed record SalesReportDay(DateOnly Day, long Invoices, long Sales, long Returns, long CashSales,
    long UpiSales, long CashCollections, long UpiCollections, long CashRefunds, long UpiRefunds)
{
    public long NetSales => Sales - Returns;
    public long NetCollections => CashSales + UpiSales + CashCollections + UpiCollections - CashRefunds - UpiRefunds;
}

internal sealed record EssentialSalesReport(IReadOnlyList<SalesReportDay> Days, long CurrentOutstanding, DateOnly BusinessToday);

public sealed partial class OwnerPreviewSession
{
    // Document dates describe trading activity. Actual payment timestamps describe
    // money movement; non-cash CreditOffset links are never cash or UPI receipts.
    internal EssentialSalesReport ReadEssentialSalesReport(OwnerBusinessPreview expected, DateOnly from, DateOnly to)
    {
        if (from > to || to.DayNumber - from.DayNumber > 365 || from.Year < 2000 || to.Year > 9998)
            throw new ArgumentException("Select a date range of up to 366 days.");
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Billing | ShopModules.SalesReports);
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: true);
            var current = OwnerScopeRepository.ReadScopes(db, tx, ownerId, scope.BusinessId, scope.LocationId,
                installationId, securityRevision).SingleOrDefault()
                ?? throw new UnauthorizedAccessException("Report access denied.");
            if (!current.InstallationSetupComplete || !current.BusinessSetupComplete ||
                current.SettingsRevision != scope.SettingsRevision ||
                !current.Modules.HasFlag(ShopModules.Billing | ShopModules.SalesReports))
                throw new InvalidOperationException("Report settings changed. Reopen reports.");

            string zone = BusinessDate.ReadTimeZone(db, tx, scope.BusinessId);
            var today = BusinessDate.FromUtc(DateTime.UtcNow, zone);
            var days = new Dictionary<DateOnly, SalesReportDay>();
            for (var day = from; day <= to; day = day.AddDays(1))
                days.Add(day, new(day, 0, 0, 0, 0, 0, 0, 0, 0, 0));
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$l", scope.LocationId);
            cmd.Parameters.AddWithValue("$currency", scope.Currency);
            cmd.Parameters.AddWithValue("$from", from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$to", to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            cmd.CommandText = $"""
                WITH balances AS (
                    SELECT {FullSaleReturn.NetTotal} AS Net,
                        COALESCE((SELECT SUM(CASE WHEN p.Direction='OUT' THEN -a.AppliedPaise ELSE a.AppliedPaise END)
                            FROM PaymentAllocations a JOIN Payments p ON p.BusinessId=a.BusinessId AND p.Id=a.PaymentId
                            WHERE a.BusinessId=d.BusinessId AND a.DocumentId=d.Id),0)+{ExchangeCredit.Net} AS Received,
                        CASE WHEN {FullSaleReturn.InvalidLinks} OR d.Currency<>$currency OR
                            EXISTS(SELECT 1 FROM PaymentAllocations a LEFT JOIN Payments p
                                ON p.BusinessId=a.BusinessId AND p.Id=a.PaymentId
                                WHERE a.BusinessId=d.BusinessId AND a.DocumentId=d.Id AND
                                (p.Id IS NULL OR p.PartyId IS NOT d.PartyId OR p.LocationId<>d.LocationId
                                OR p.Currency<>d.Currency OR a.AppliedPaise<>p.AmountPaise
                                OR NOT ({CollectionReversal.ValidSalePayment} OR {FullSaleReturn.ValidRefund})
                                OR (SELECT COUNT(*) FROM PaymentAllocations ax WHERE ax.BusinessId=p.BusinessId AND ax.PaymentId=p.Id)<>1))
                            THEN 1 ELSE 0 END AS Invalid
                    FROM Documents d WHERE d.BusinessId=$b AND d.LocationId=$l AND d.Type='Sale' AND d.State='Posted'
                )
                SELECT COALESCE(SUM(Net-Received),0),
                    COALESCE(SUM(CASE WHEN Invalid<>0 OR Net<0 OR Received<0 OR Received>Net THEN 1 ELSE 0 END),0)
                FROM balances;
                """;
            long outstanding;
            using (var row = cmd.ExecuteReader())
            {
                if (!row.Read() || row.GetInt64(1) != 0)
                    throw new InvalidOperationException("Sales balances require reconciliation.");
                outstanding = row.GetInt64(0);
            }
            cmd.CommandText = """
                SELECT BusinessDate,SUM(CASE WHEN Type='Sale' THEN 1 ELSE 0 END),
                    SUM(CASE WHEN Type='Sale' THEN TotalPaise ELSE 0 END),
                    SUM(CASE WHEN Type='SaleReturn' THEN TotalPaise ELSE 0 END)
                FROM Documents WHERE BusinessId=$b AND LocationId=$l AND Currency=$currency AND State='Posted'
                    AND Type IN ('Sale','SaleReturn') AND BusinessDate BETWEEN $from AND $to
                GROUP BY BusinessDate;
                """;
            using (var row = cmd.ExecuteReader())
                while (row.Read())
                {
                    var day = DateOnly.ParseExact(row.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    days[day] = days[day] with { Invoices = row.GetInt64(1), Sales = row.GetInt64(2), Returns = row.GetInt64(3) };
                }

            // Include a UTC day of padding on either end, then classify using the
            // actual configured business timezone (not the computer timezone).
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$l", scope.LocationId);
            cmd.Parameters.AddWithValue("$currency", scope.Currency);
            cmd.Parameters.AddWithValue("$start", from.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$end", to.AddDays(2).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            cmd.CommandText = """
                SELECT CreatedUtc,Method,Purpose,AmountPaise,Currency
                FROM Payments WHERE BusinessId=$b AND LocationId=$l
                    AND Purpose IN ('Sale','Collection','SaleRefund') AND CreatedUtc >= $start AND CreatedUtc < $end
                ORDER BY Id;
                """;
            using (var row = cmd.ExecuteReader())
                while (row.Read())
                {
                    var stamp = DateTimeOffset.Parse(row.GetString(0), CultureInfo.InvariantCulture);
                    var day = BusinessDate.FromUtc(stamp.UtcDateTime, zone);
                    if (!days.TryGetValue(day, out var entry)) continue;
                    if (row.GetString(4) != scope.Currency)
                        throw new InvalidOperationException("Payment currency requires reconciliation.");
                    long amount = row.GetInt64(3);
                    days[day] = (row.GetString(1), row.GetString(2)) switch
                    {
                        ("Cash", "Sale") => entry with { CashSales = checked(entry.CashSales + amount) },
                        ("UPI", "Sale") => entry with { UpiSales = checked(entry.UpiSales + amount) },
                        ("Cash", "Collection") => entry with { CashCollections = checked(entry.CashCollections + amount) },
                        ("UPI", "Collection") => entry with { UpiCollections = checked(entry.UpiCollections + amount) },
                        ("Cash", "SaleRefund") => entry with { CashRefunds = checked(entry.CashRefunds + amount) },
                        ("UPI", "SaleRefund") => entry with { UpiRefunds = checked(entry.UpiRefunds + amount) },
                        _ => throw new InvalidOperationException("Unsupported payment method.")
                    };
                }
            tx.Commit();
            return new(days.Values.OrderBy(x => x.Day).ToArray(), outstanding, today);
        }
    }
}
