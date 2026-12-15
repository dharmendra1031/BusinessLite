using System.Globalization;
using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using BusinessLite.Core.Security;

namespace BusinessLite.Core.Setup;

internal sealed record SalesReportDay(DateOnly Day, long Invoices, long Sales, long Returns, long CashSales,
    long UpiSales, long CashCollections, long UpiCollections, long CashRefunds, long UpiRefunds, long Purchases = 0, long PurchaseReturns = 0,
    long KnownCost = 0, long KnownCostNetSales = 0, long MissingCostLines = 0, long RoundOff = 0)
{
    public long NetPurchases => Purchases - PurchaseReturns;
    public long KnownGrossProfit => KnownCostNetSales - KnownCost;
    public long? GrossProfit => MissingCostLines == 0 ? NetSales - KnownCost : null;
    public long MerchandiseNetSales => checked(Sales - Returns);
    public long NetSales => checked(MerchandiseNetSales + RoundOff);
    public long NetCollections => CashSales + UpiSales + CashCollections + UpiCollections - CashRefunds - UpiRefunds;
}

[Flags]
internal enum ReportSection
{
    Sales = 1, Purchase = 2, Profit = 4, Stock = 8, Outstanding = 16, Closing = 32,
    All = Sales | Purchase | Profit | Stock | Outstanding | Closing
}

internal sealed record StockReportRow(long ProductId, string Name, string Unit, decimal? Quantity, long? Value, string Status);
internal sealed record EssentialSalesReport(IReadOnlyList<SalesReportDay> Days, long CurrentOutstanding, DateOnly BusinessToday,
    bool PurchaseEnabled, bool InventoryEnabled, IReadOnlyList<StockReportRow> Stock,
    IReadOnlyList<OutstandingReportRow> Outstanding, IReadOnlyList<ClosingReportRow> Closings);

public sealed partial class OwnerPreviewSession
{
    // Document dates describe trading activity. Actual payment timestamps describe
    // money movement; non-cash CreditOffset links are never cash or UPI receipts.
    internal EssentialSalesReport ReadEssentialSalesReport(OwnerBusinessPreview expected, DateOnly from, DateOnly to, ReportSection section = ReportSection.All)
    {
        if (section == 0 || (section & ~ReportSection.All) != 0)
            throw new ArgumentException("Select a supported report.");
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
            bool v10 = DocumentPayable.HasRoundOff(db, tx);
            long outstanding = 0;
            if (section.HasFlag(ReportSection.Outstanding))
            {
                cmd.CommandText = $"""
                    WITH balances AS MATERIALIZED (
                        SELECT {FullSaleReturn.NetTotalFor(v10)} AS Net,
                            COALESCE((SELECT SUM(CASE WHEN p.Direction='OUT' THEN -a.AppliedPaise ELSE a.AppliedPaise END)
                                FROM PaymentAllocations a JOIN Payments p ON p.BusinessId=a.BusinessId AND p.Id=a.PaymentId
                                WHERE a.BusinessId=d.BusinessId AND a.DocumentId=d.Id),0)+{ExchangeCredit.NetFor(v10)} AS Received,
                            CASE WHEN {FullSaleReturn.InvalidLinksFor(v10)} OR d.Currency<>$currency OR
                                EXISTS(SELECT 1 FROM PaymentAllocations a LEFT JOIN Payments p
                                    ON p.BusinessId=a.BusinessId AND p.Id=a.PaymentId
                                    WHERE a.BusinessId=d.BusinessId AND a.DocumentId=d.Id AND
                                    (p.Id IS NULL OR p.PartyId IS NOT d.PartyId OR p.LocationId<>d.LocationId
                                    OR p.Currency<>d.Currency OR a.AppliedPaise<>p.AmountPaise
                                    OR NOT ({CollectionReversal.ValidSalePayment} OR {FullSaleReturn.ValidRefundFor(v10)})
                                    OR (SELECT COUNT(*) FROM PaymentAllocations ax WHERE ax.BusinessId=p.BusinessId AND ax.PaymentId=p.Id)<>1))
                                THEN 1 ELSE 0 END AS Invalid
                        FROM Documents d WHERE d.BusinessId=$b AND d.LocationId=$l AND d.Type='Sale' AND d.State='Posted'
                    )
                    SELECT COALESCE(SUM(Net-Received),0),
                        COALESCE(SUM(CASE WHEN Invalid<>0 OR Net<0 OR Received<0 OR Received>Net THEN 1 ELSE 0 END),0)
                    FROM balances;
                    """;
                using var row = cmd.ExecuteReader();
                if (!row.Read() || row.GetInt64(1) != 0)
                    throw new InvalidOperationException("Sales balances require reconciliation.");
                outstanding = row.GetInt64(0);
            }
            if ((section & (ReportSection.Sales | ReportSection.Profit)) != 0)
            {
                string adjustment = v10 ? "COALESCE(RoundOffPaise,0)" : "0";
                cmd.CommandText = $"""
                    SELECT BusinessDate,SUM(CASE WHEN Type='Sale' THEN 1 ELSE 0 END),
                        SUM(CASE WHEN Type='Sale' THEN TotalPaise ELSE 0 END),
                        SUM(CASE WHEN Type='SaleReturn' THEN TotalPaise ELSE 0 END),
                        SUM(CASE WHEN Type='Sale' THEN {adjustment} ELSE -({adjustment}) END)
                    FROM Documents WHERE BusinessId=$b AND LocationId=$l AND Currency=$currency AND State='Posted'
                        AND Type IN ('Sale','SaleReturn') AND BusinessDate BETWEEN $from AND $to
                    GROUP BY BusinessDate;
                    """;
                using (var row = cmd.ExecuteReader())
                    while (row.Read())
                    {
                        var day = DateOnly.ParseExact(row.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                        days[day] = days[day] with { Invoices = row.GetInt64(1), Sales = row.GetInt64(2), Returns = row.GetInt64(3), RoundOff = row.GetInt64(4) };
                    }

            }
            if (section.HasFlag(ReportSection.Profit))
            {
                // Cost is the original posted line snapshot, never a current purchase rate.
                // Return cost reverses COGS on the return date. Unknown costs stay unknown.
                cmd.CommandText = """
                    SELECT d.BusinessDate,
                        SUM(CASE WHEN dl.CostPaise IS NOT NULL THEN CASE WHEN d.Type='Sale' THEN dl.CostPaise ELSE -dl.CostPaise END ELSE 0 END),
                        SUM(CASE WHEN dl.CostPaise IS NOT NULL THEN CASE WHEN d.Type='Sale' THEN dl.NetPaise ELSE -dl.NetPaise END ELSE 0 END),
                        SUM(CASE WHEN dl.CostPaise IS NULL THEN 1 ELSE 0 END)
                    FROM Documents d JOIN DocumentLines dl ON dl.BusinessId=d.BusinessId AND dl.DocumentId=d.Id
                    WHERE d.BusinessId=$b AND d.LocationId=$l AND d.Currency=$currency AND d.State='Posted'
                        AND d.Type IN ('Sale','SaleReturn') AND d.BusinessDate BETWEEN $from AND $to
                    GROUP BY d.BusinessDate;
                    """;
                using (var row = cmd.ExecuteReader())
                    while (row.Read())
                    {
                        var day = DateOnly.ParseExact(row.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                        days[day] = days[day] with { KnownCost = row.GetInt64(1), KnownCostNetSales = row.GetInt64(2), MissingCostLines = row.GetInt64(3) };
                    }

            }
            bool purchaseEnabled = current.Modules.HasFlag(ShopModules.Purchase);
            bool inventoryEnabled = current.Modules.HasFlag(ShopModules.Inventory);
            if (purchaseEnabled && section.HasFlag(ReportSection.Purchase))
            {
                cmd.CommandText = """
                    SELECT BusinessDate,SUM(CASE WHEN Type='PurchaseInvoice' THEN TotalPaise ELSE 0 END),
                        SUM(CASE WHEN Type='PurchaseReturn' THEN TotalPaise ELSE 0 END)
                    FROM Documents WHERE BusinessId=$b AND LocationId=$l AND Currency=$currency AND State='Posted'
                        AND Type IN ('PurchaseInvoice','PurchaseReturn') AND BusinessDate BETWEEN $from AND $to
                    GROUP BY BusinessDate;
                    """;
                using var row = cmd.ExecuteReader();
                while (row.Read())
                {
                    var day = DateOnly.ParseExact(row.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    days[day] = days[day] with { Purchases = row.GetInt64(1), PurchaseReturns = row.GetInt64(2) };
                }
            }

            if (section.HasFlag(ReportSection.Sales))
            {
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
            }
            var stock = new List<StockReportRow>();
            if (inventoryEnabled && section.HasFlag(ReportSection.Stock))
            {
                cmd.Parameters.Clear();
                cmd.Parameters.AddWithValue("$b", scope.BusinessId);
                cmd.Parameters.AddWithValue("$l", scope.LocationId);
                cmd.CommandText = """
                    SELECT bp.Id,bp.DisplayName,u.Code,u.TicksPerUnit,COUNT(sb.Epoch),MAX(sb.BaseTicks),MAX(sb.ValuePaise)
                    FROM BusinessProducts bp
                    JOIN ProductUnits pu ON pu.BusinessId=bp.BusinessId AND pu.BusinessProductId=bp.Id AND pu.IsBase=1
                    JOIN Units u ON u.Id=pu.UnitId
                    LEFT JOIN StockBalances sb ON sb.BusinessId=bp.BusinessId AND sb.LocationId=$l AND sb.BusinessProductId=bp.Id
                    WHERE bp.BusinessId=$b AND (bp.TrackStock=1 OR sb.Epoch IS NOT NULL)
                    GROUP BY bp.Id,bp.DisplayName,u.Code,u.TicksPerUnit ORDER BY bp.DisplayName,bp.Id;
                    """;
                using var row = cmd.ExecuteReader();
                while (row.Read())
                {
                    long epochs = row.GetInt64(4);
                    decimal? quantity = epochs == 0 ? 0m : epochs == 1 ? (decimal)row.GetInt64(5) / row.GetInt32(3) : null;
                    long? value = epochs == 0 ? 0L : epochs == 1 && !row.IsDBNull(6) ? row.GetInt64(6) : null;
                    string status = epochs > 1 ? "Reconcile epochs" : value is null ? "Unknown cost" : quantity == 0 ? "Out of stock" : "Available";
                    stock.Add(new(row.GetInt64(0), row.GetString(1), row.GetString(2), quantity, value, status));
                }
            }
            var partyBalances = section.HasFlag(ReportSection.Outstanding)
                ? SettlementReports.ReadOutstanding(db, tx, current)
                : Array.Empty<OutstandingReportRow>();
            if (partyBalances.Sum(x => x.InvoiceDue) != outstanding)
                throw new InvalidOperationException("Party outstanding does not match invoice balances.");
            var closings = section.HasFlag(ReportSection.Closing) && current.Modules.HasFlag(ShopModules.CashRegister)
                ? SettlementReports.ReadClosings(db, tx, current, zone, from, to)
                : Array.Empty<ClosingReportRow>();
            tx.Commit();
            return new(days.Values.OrderBy(x => x.Day).ToArray(), outstanding, today, purchaseEnabled, inventoryEnabled,
                stock.AsReadOnly(), partyBalances, closings);
        }
    }
}
