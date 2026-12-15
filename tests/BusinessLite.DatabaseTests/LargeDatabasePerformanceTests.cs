using System.Diagnostics;
using System.Globalization;
using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public sealed class LargeDatabasePerformanceTests
{
    [TestMethod]
    public void LargeDatabaseProductionPaths()
    {
        bool large = Environment.GetEnvironmentVariable("BUSINESSLITE_FINANCIAL_SCALE") == "10000000";
        int invoiceCount = large ? 10_000_000 : 100_000;
        long historicalPaise = large ? 2_000L : 1_000L;
        long expectedSales = checked(invoiceCount * historicalPaise);
        long expectedPaid = expectedSales / 2;
        long expectedPartyDue = expectedPaid / 10_000;
        string folder = Path.Combine(Path.GetTempPath(), "BusinessLite-Scale-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "scale.db");
        try
        {
            const string dev = "Synthetic-Developer-123", password = "Synthetic-Owner-456";
            DeveloperSetup.Commission(path, "developer", "Developer", dev);
            long business = DeveloperSetup.StageBusiness(path, "developer", dev, "Benchmark shop", "Retail",
                ShopProfile.FullRetail, "owner", "Owner", password);
            using var session = OwnerAccess.SignIn(path, "owner", password, () => true);
            var staged = session.ListBusinesses().Single();
            // This licence callback is confined to a disposable Core test, never shipped.
            if (!staged.Modules.HasFlag(ShopModules.SalesReports))
                DeveloperSetup.SaveStagedModules(path, "developer", dev, business, staged.SettingsRevision,
                    staged.Modules | ShopModules.SalesReports, "owner", password);
            var seedTime = Stopwatch.StartNew();
            using (var db = LocalDatabase.Open(path))
            using (var tx = db.BeginTransaction(deferred: false))
            using (var cmd = db.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.Parameters.AddWithValue("$b", business);
                cmd.Parameters.AddWithValue("$l", staged.LocationId);
                cmd.Parameters.AddWithValue("$actor", staged.OwnerId);
                cmd.Parameters.AddWithValue("$count", invoiceCount);
                cmd.Parameters.AddWithValue("$paidCount", invoiceCount / 2);
                cmd.Parameters.AddWithValue("$amount", historicalPaise);
                // Direct SQL seeds only historical synthetic fixtures, not timed sales.
                // Keep normal constraints, triggers and the production schema enabled.
                cmd.CommandText = """
                    CREATE TEMP TABLE fixture_numbers(n INTEGER PRIMARY KEY);
                    WITH RECURSIVE seq(n) AS (VALUES(1) UNION ALL SELECT n+1 FROM seq WHERE n<$count)
                    INSERT INTO fixture_numbers SELECT n FROM seq;
                    INSERT OR IGNORE INTO Units(Code,Name,Dimension,TicksPerUnit) VALUES('PCS','Piece','Count',1);
                    INSERT INTO Products(Id,Name,BaseUnitId)
                    SELECT n,printf('ITEM %05d',n),(SELECT Id FROM Units WHERE Code='PCS')
                    FROM fixture_numbers WHERE n<=50000;
                    INSERT INTO BusinessProducts(Id,BusinessId,ProductId,DisplayName,SearchKey,SkuKey,SellingPricePaise)
                    SELECT n,$b,n,printf('ITEM %05d',n),printf('ITEM %05d',n),printf('SKU-%05d',n),1000
                    FROM fixture_numbers WHERE n<=50000;
                    INSERT INTO ProductUnits(Id,BusinessId,BusinessProductId,UnitId,Numerator,Denominator,IsBase)
                    SELECT n,$b,n,(SELECT Id FROM Units WHERE Code='PCS'),1,1,1
                    FROM fixture_numbers WHERE n<=50000;
                    INSERT INTO ProductCodes(Id,BusinessId,BusinessProductId,ProductUnitId,CodeKey)
                    SELECT n,$b,n,n,printf('BENCH-%05d',n) FROM fixture_numbers WHERE n<=50000;
                    INSERT INTO Parties(Id,BusinessId,Name,Role,CreditLimitPaise)
                    SELECT 100000+n,$b,printf('Customer %05d',n),'Customer',100000
                    FROM fixture_numbers WHERE n<=10000;
                    INSERT INTO Documents(Id,BusinessId,LocationId,Type,State,Series,PartyId,Currency,BusinessDate,CreatedUtc,
                        ActorUserId,SubtotalPaise,DiscountPaise,TotalPaise,ReceiptProfileId,PartyNameSnapshot,CreditDueDate)
                    SELECT n,$b,$l,'Sale','Draft','S',100001+(n-1)%10000,'INR','2026-01-01','2026-01-01T06:00:00Z',
                        $actor,$amount,0,$amount,(SELECT Id FROM ReceiptProfiles WHERE BusinessId=$b ORDER BY Version DESC LIMIT 1),
                        printf('Customer %05d',1+(n-1)%10000),
                        CASE WHEN n>$paidCount THEN '2026-01-31' ELSE NULL END
                    FROM fixture_numbers;
                    INSERT INTO DocumentLines(Id,BusinessId,DocumentId,LineNo,BusinessProductId,ProductUnitId,
                        ProductNameSnapshot,UnitCodeSnapshot,QuantityTicks,BaseQuantityTicks,ConversionNumerator,ConversionDenominator,
                        RatePaise,GrossPaise,DiscountPaise,NetPaise,StockApplicable)
                    SELECT n,$b,n,1,1+(n-1)%50000,1+(n-1)%50000,printf('ITEM %05d',1+(n-1)%50000),
                        'PCS',1,1,1,1,$amount,$amount,0,$amount,0 FROM fixture_numbers;
                    UPDATE Documents SET State='Posted',Number=Id,PostedUtc=CreatedUtc,
                        RequestKey=printf('seed-%d',Id),RequestHash=printf('%064d',Id) WHERE BusinessId=$b;
                    INSERT INTO Payments(Id,BusinessId,LocationId,PartyId,Direction,Method,Purpose,AmountPaise,Currency,
                        CreatedUtc,ActorUserId,RequestKey,RequestHash)
                    SELECT n,$b,$l,100001+(n-1)%10000,'IN','UPI','Sale',$amount,'INR','2026-01-01T06:00:00Z',
                        $actor,printf('seed-%d:UPI',n),printf('%064d',n)
                    FROM fixture_numbers WHERE n<=$paidCount;
                    INSERT INTO PaymentAllocations(BusinessId,PaymentId,DocumentId,Currency,AppliedPaise)
                    SELECT $b,n,n,'INR',$amount FROM fixture_numbers WHERE n<=$paidCount;
                    INSERT INTO KhataEntries(BusinessId,LocationId,PartyId,AmountPaise,Currency,BusinessDate,Memo,CreatedUtc,
                        ActorUserId,RequestKey,RequestHash)
                    SELECT $b,$l,100000+n,700,'INR','2026-01-01','Synthetic prior debt','2026-01-01T06:00:00Z',
                        $actor,printf('%032d',n),printf('%064d',n) FROM fixture_numbers WHERE n<=10000;
                    UPDATE NumberSequences SET NextNumber=$count+1 WHERE BusinessId=$b AND Type='Sale' AND Series='S';
                    UPDATE InstallationSettings SET SetupComplete=1;
                    UPDATE Businesses SET SetupComplete=1 WHERE Id=$b;
                    DROP TABLE fixture_numbers;
                    """;
                cmd.ExecuteNonQuery();
                tx.Commit();
            }
            seedTime.Stop();
            var scope = session.ListBusinesses().Single();
            var day = new DateOnly(2026, 1, 1);
            Console.WriteLine(FormattableString.Invariant(
                $"SCALE fixture: 50000 products, {invoiceCount} invoices, {invoiceCount / 2} payments, 10000 customers, 10000 Khata debts; seed_ms={seedTime.Elapsed.TotalMilliseconds:F1}; OS={Environment.OSVersion}; CPUs={Environment.ProcessorCount}"));

            Measure("barcode_lookup", 30, i =>
            {
                int id = 50000 - i;
                var match = session.ScanPosPreview(business, scope.LocationId, "BENCH-" + id.ToString("D5", CultureInfo.InvariantCulture));
                Check(match?.ProductId == id, "Exact barcode identity");
            });
            Measure("sku_search", 20, i =>
            {
                int id = 50000 - i;
                var results = session.SearchStagedProducts(business, scope.LocationId, "SKU-" + id.ToString("D5", CultureInfo.InvariantCulture));
                Check(results.Count == 1 && results[0].Id == id, "Exact SKU identity");
            });
            Measure("name_prefix_search", 20, i =>
            {
                var results = session.SearchStagedProducts(business, scope.LocationId, "ITEM " + (10 + i).ToString(CultureInfo.InvariantCulture), 50);
                Check(results.Count == 50, "Bounded name results");
            });
            Measure("missing_product_search", 20, _ =>
                Check(session.SearchStagedProducts(business, scope.LocationId, "NO MATCH").Count == 0, "Missing product"));
            Measure("daily_sales_report", 5, _ =>
            {
                var report = session.ReadEssentialSalesReport(scope, day, day, ReportSection.Sales);
                Check(report.Days.Single().NetSales == expectedSales &&
                    report.Days.Single().NetCollections == expectedPaid, "Daily report totals");
            });
            Measure(large ? "order_register_10m" : "order_register_100k", 5, _ =>
            {
                var register = session.ReadOrderRegister(scope, long.MaxValue, "", "All", day, day);
                Check(register.Count == invoiceCount && register.Rows.Count == 51 &&
                    register.Total == expectedSales && register.Balance == expectedSales - expectedPaid, "Historical register reconciliation");
            });
            Measure("outstanding_10k", 5, _ =>
            {
                var report = session.ReadEssentialSalesReport(scope, day, day, ReportSection.Outstanding);
                Check(report.CurrentOutstanding == expectedSales - expectedPaid && report.Outstanding.Count == 10000 &&
                    report.Outstanding.Sum(x => x.Receivable) == expectedSales - expectedPaid + 7_000_000 &&
                    report.Outstanding.All(x => x.InvoiceDue == expectedPartyDue && x.KhataDue == 700),
                    "Batched outstanding reconciliation");
            });
            var cart = new PosPreviewCart();
            for (int i = 1; i <= 20; i++)
            {
                var match = session.ScanPosPreview(business, scope.LocationId, "BENCH-" + i.ToString("D5", CultureInfo.InvariantCulture))
                    ?? throw new InvalidOperationException("Benchmark item missing.");
                cart.Add(match, match.Unit.TicksPerUnit);
            }
            int posted = 0;
            Measure("checkout_20_lines_and_ack", 20, _ =>
            {
                var pending = session.PostOperationalSale(scope, cart.Lines, 20000, 0, 20000, 0, true);
                Check(pending.Receipt?.TotalPaise == 20000 && pending.Receipt.Number == invoiceCount + 1L + posted, "Actual committed invoice");
                session.AcknowledgePendingSale(scope, pending);
                posted++;
            });
            using (var db = LocalDatabase.Open(path))
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM Documents WHERE State='Posted';";
                Check(Convert.ToInt64(cmd.ExecuteScalar()) == invoiceCount + posted, "No duplicate checkout");
                cmd.CommandText = "PRAGMA foreign_key_check;";
                Check(cmd.ExecuteScalar() is null, "Scale fixture foreign keys");
                cmd.CommandText = "PRAGMA integrity_check;";
                Check((string?)cmd.ExecuteScalar() == "ok", "Scale fixture integrity");
            }
            Console.WriteLine(FormattableString.Invariant($"FINANCIAL historical_invoices={invoiceCount}; sales_paise={expectedSales}; received_paise={expectedPaid}; outstanding_paise={expectedSales - expectedPaid}; reconciliation_difference_paise=0"));
            Console.WriteLine(FormattableString.Invariant($"SCALE database_bytes={new FileInfo(path).Length}; committed_benchmark_sales={posted}"));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static void Measure(string name, int samples, Action<int> action)
    {
        // One warm-up, then independent measured calls. Checkout warm-up is a real additional sale.
        action(0);
        var values = new double[samples];
        for (int i = 0; i < samples; i++)
        {
            long start = Stopwatch.GetTimestamp();
            action(i);
            values[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        Array.Sort(values);
        double p50 = values[(int)Math.Ceiling(samples * 0.50) - 1];
        double p95 = values[(int)Math.Ceiling(samples * 0.95) - 1];
        Console.WriteLine(FormattableString.Invariant(
            $"SCALE {name}: n={samples}; p50_ms={p50:F2}; p95_ms={p95:F2}; max_ms={values[^1]:F2}"));
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
