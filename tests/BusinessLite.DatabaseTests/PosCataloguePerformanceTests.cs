using System.Diagnostics;
using System.Globalization;
using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public sealed class PosCataloguePerformanceTests
{
    [TestMethod]
    public void ActualPosCatalogueAtThreeSizes()
    {
        string folder = Path.Combine(Path.GetTempPath(), "BusinessLite-POSBench-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            foreach (int count in new[] { 2000, 10000, 50000 })
                RunFixture(Path.Combine(folder, "pos-" + count + ".db"), count);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static void RunFixture(string path, int count)
    {
        const string dev = "Synthetic-Developer-123", password = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long business = DeveloperSetup.StageBusiness(path, "developer", dev, "POS benchmark", "Retail",
            ShopProfile.FullRetail, "owner", "Owner", password);
        using var session = OwnerAccess.SignIn(path, "owner", password, () => true);
        var scope = session.ListBusinesses().Single();
        byte[] photo = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVQIHWP4z8DwHwAFgAI/ScLbtAAAAABJRU5ErkJggg==");
        var seed = Stopwatch.StartNew();
        using (var db = LocalDatabase.Open(path))
        using (var tx = db.BeginTransaction(deferred: false))
        using (var cmd = db.CreateCommand())
        {
            MasterImageSchemaMigration.Apply(db, tx);
            string day = BusinessDate.FromUtc(DateTime.UtcNow, BusinessDate.ReadTimeZone(db, tx, business))
                .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$b", business);
            cmd.Parameters.AddWithValue("$l", scope.LocationId);
            cmd.Parameters.AddWithValue("$actor", scope.OwnerId);
            cmd.Parameters.AddWithValue("$count", count);
            cmd.Parameters.AddWithValue("$day", day);
            cmd.Parameters.AddWithValue("$utc", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$photo", photo);
            // Disposable production-schema fixtures: no production sales or customer data.
            cmd.CommandText = """
                CREATE TEMP TABLE fixture_numbers(n INTEGER PRIMARY KEY);
                WITH RECURSIVE seq(n) AS (VALUES(1) UNION ALL SELECT n+1 FROM seq WHERE n<MAX($count,10000))
                INSERT INTO fixture_numbers SELECT n FROM seq;
                INSERT OR IGNORE INTO Units(Code,Name,Dimension,TicksPerUnit) VALUES('PCS','Piece','Count',1);
                INSERT INTO Categories(Id,BusinessId,Name,NameKey,ParentId) VALUES
                  (1,$b,'राशन','RATION',NULL),(2,$b,'दालें','DAL',1),(3,$b,'अरहर','ARHAR',2),
                  (4,$b,'चीनी','SUGAR',1);
                INSERT INTO Products(Id,Name,BaseUnitId,Brand)
                SELECT n,printf('%s ITEM %05d',CASE WHEN n%2=1 THEN 'अरहर दाल' ELSE 'चीनी' END,n),
                    (SELECT Id FROM Units WHERE Code='PCS'),CASE WHEN n%2=1 THEN 'Local' ELSE 'Other' END
                FROM fixture_numbers WHERE n<=$count;
                INSERT INTO BusinessProducts(Id,BusinessId,ProductId,CategoryId,DisplayName,SearchKey,SkuKey,SellingPricePaise)
                SELECT Id,$b,Id,CASE WHEN Id%2=1 THEN 3 ELSE 4 END,Name,Name,printf('SKU-%05d',Id),1000
                FROM Products;
                INSERT INTO ProductUnits(Id,BusinessId,BusinessProductId,UnitId,Numerator,Denominator,IsBase)
                SELECT Id,$b,Id,(SELECT Id FROM Units WHERE Code='PCS'),1,1,1 FROM Products;
                INSERT INTO ProductCodes(Id,BusinessId,BusinessProductId,ProductUnitId,CodeKey)
                SELECT Id,$b,Id,Id,printf('BENCH-%05d',Id) FROM Products;
                INSERT INTO MasterImages(BusinessId,Kind,TargetId,CategoryId,Content)
                SELECT $b,'Category',Id,Id,$photo FROM Categories;
                INSERT INTO MasterImages(BusinessId,Kind,TargetId,BusinessProductId,Content)
                SELECT $b,'Product',Id,Id,$photo FROM BusinessProducts;
                INSERT INTO Documents(Id,BusinessId,LocationId,Type,State,Series,Currency,BusinessDate,CreatedUtc,
                    ActorUserId,SubtotalPaise,DiscountPaise,TotalPaise,ReceiptProfileId)
                SELECT n,$b,$l,'Sale','Draft','S','INR',$day,$utc,$actor,1000,0,1000,
                    (SELECT Id FROM ReceiptProfiles WHERE BusinessId=$b ORDER BY Version DESC LIMIT 1)
                FROM fixture_numbers WHERE n<=10000;
                INSERT INTO DocumentLines(Id,BusinessId,DocumentId,LineNo,BusinessProductId,ProductUnitId,
                    ProductNameSnapshot,UnitCodeSnapshot,QuantityTicks,BaseQuantityTicks,ConversionNumerator,ConversionDenominator,
                    RatePaise,GrossPaise,DiscountPaise,NetPaise,StockApplicable)
                SELECT n,$b,n,1,p.Id,p.Id,p.Name,'PCS',1,1,1,1,1000,1000,0,1000,0
                FROM fixture_numbers f JOIN Products p ON p.Id=CASE WHEN f.n%2=0 THEN 1 ELSE 2+f.n%20 END
                WHERE n<=10000;
                UPDATE Documents SET State='Posted',Number=Id,PostedUtc=CreatedUtc,
                    RequestKey=printf('pos-seed-%d',Id),RequestHash=printf('%064d',Id) WHERE BusinessId=$b;
                INSERT INTO Payments(Id,BusinessId,LocationId,Direction,Method,Purpose,AmountPaise,Currency,
                    CreatedUtc,ActorUserId,RequestKey,RequestHash)
                SELECT n,$b,$l,'IN','UPI','Sale',1000,'INR',$utc,$actor,printf('pos-seed-%d:UPI',n),printf('%064d',n)
                FROM fixture_numbers WHERE n<=10000;
                INSERT INTO PaymentAllocations(BusinessId,PaymentId,DocumentId,Currency,AppliedPaise)
                SELECT $b,n,n,'INR',1000 FROM fixture_numbers WHERE n<=10000;
                UPDATE NumberSequences SET NextNumber=10001 WHERE BusinessId=$b AND Type='Sale' AND Series='S';
                UPDATE InstallationSettings SET SetupComplete=1;
                UPDATE Businesses SET SetupComplete=1 WHERE Id=$b;
                DROP TABLE fixture_numbers;
                """;
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
        scope = session.ListBusinesses().Single();
        Console.WriteLine(FormattableString.Invariant(
            $"POSBENCH fixture products={count}; invoices=10000; images={count}; image_bytes={photo.Length}; seed_ms={seed.Elapsed.TotalMilliseconds:F2}; db_bytes={new FileInfo(path).Length}"));
        PosCataloguePage Read(string term = "", long? category = null, string? brand = null, int offset = 0,
            bool popular = false, IReadOnlyList<long>? favourites = null)
            => session.ReadPosCatalogue(business, scope.LocationId, category, term, 0, offset, brand, popular, favourites);
        string Code(int id) => id.ToString("D5", CultureInfo.InvariantCulture);
        void Page(PosCataloguePage page, int expected)
        {
            Check(page.Items.Count == expected && page.Items.All(p => p.Photo is not null) &&
                page.Items.Select(p => p.Product.Id).Distinct().Count() == expected, "Bounded distinct rows and stored photo reads");
        }
        Measure(count, "barcode", i =>
        {
            int id = count - i;
            Check(session.ScanPosPreview(business, scope.LocationId, "BENCH-" + Code(id))?.ProductId == id, "Exact scanner match");
        });
        Measure(count, "exact_sku", i =>
        {
            int id = count - i;
            var page = Read("SKU-" + Code(id));
            Page(page, 1);
            Check(page.Items[0].Product.Id == id, "Exact SKU");
        });
        Measure(count, "prefix", _ => { var page = Read("अरहर"); Page(page, 24); Check(page.MoreProducts, "Prefix pagination"); });
        Measure(count, "hinglish", i =>
        {
            int id = count - 1 - 2 * i;
            var page = Read("toor " + Code(id));
            Page(page, 1);
            Check(page.Items[0].Product.Id == id, "Synonym and multiple words");
        });
        Measure(count, "brand", _ =>
        {
            var page = Read(brand: "Local");
            Page(page, 24);
            Check(page.Items.All(p => p.Product.Brand == "Local"), "Brand isolation");
        });
        Measure(count, "category", _ =>
        {
            var page = Read(category: 2);
            Page(page, 24);
            Check(page.Items.All(p => p.Product.CategoryId == 3) && page.Brands.SequenceEqual(new[] { "Local" }) &&
                page.Categories.Single().Photo is not null, "Descendant category and scoped brands");
        });
        Measure(count, "favourites", _ =>
        {
            var page = Read(favourites: [1, count, count + 1L]);
            Page(page, 2);
            Check(page.Items.Select(p => p.Product.Id).ToHashSet().SetEquals(new long[] { 1, count }), "Favourite membership");
        });
        Measure(count, "popular", _ =>
        {
            var page = Read(popular: true);
            Page(page, 24);
            Check(page.Items[0].Product.Id == 1, "Most billed item ranks first");
        });
        Measure(count, "last_page", _ =>
        {
            var page = Read(offset: count - 24);
            Page(page, 24);
            Check(!page.MoreProducts, "No catalogue truncation");
        });
        Measure(count, "missing", _ => Page(Read("NO SUCH PRODUCT"), 0));
        using (var db = LocalDatabase.Open(path))
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "PRAGMA foreign_key_check;";
            Check(cmd.ExecuteScalar() is null, "Fixture foreign keys");
            cmd.CommandText = "PRAGMA integrity_check;";
            Check((string?)cmd.ExecuteScalar() == "ok", "Fixture integrity");
        }
    }

    private static void Measure(int count, string name, Action<int> action)
    {
        action(0);
        var samples = new double[20];
        for (int i = 0; i < samples.Length; i++)
        {
            long started = Stopwatch.GetTimestamp();
            action(i);
            samples[i] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
        Array.Sort(samples);
        Console.WriteLine(FormattableString.Invariant(
            $"POSBENCH products={count}; op={name}; n=20; p50_ms={samples[9]:F2}; p95_ms={samples[18]:F2}; max_ms={samples[^1]:F2}"));
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
