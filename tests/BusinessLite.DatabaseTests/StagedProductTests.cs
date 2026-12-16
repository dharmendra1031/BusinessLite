using BusinessLite.Core.Parties;
using BusinessLite.Core.Database;
using BusinessLite.Core.Setup;
using BusinessLite.Core.Products;
using Microsoft.Data.Sqlite;

internal static class StagedProductTests
{
    internal static void Run(string folder)
    {
        string path = Path.Combine(folder, "catalogue.db");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long a = DeveloperSetup.StageBusiness(path, "developer", dev, "Snacks", "Counter", ShopProfile.BillingOnly, "owner", "Owner", pw);
        long b = DeveloperSetup.StageBusiness(path, "developer", dev, "Retail", "Kirana", ShopProfile.FullRetail, "owner", "", pw, true);
        long c = DeveloperSetup.StageBusiness(path, "developer", dev, "Other", "Retail", ShopProfile.FullRetail, "other", "Other", pw);
        using var session = OwnerAccess.SignIn(path, "owner", pw);
        var x = session.ListBusinesses().Single(s => s.BusinessId == a);
        var y = session.ListBusinesses().Single(s => s.BusinessId == b);
        Check(OwnerPreviewSession.StandardUnits.Any(u => u.Code == "PCS") && OwnerPreviewSession.StandardUnits.Any(u => u.Code == "KG" && u.TicksPerUnit == 1000), "Standard unit definitions");
        long samosa = session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new(" Samosa ", "PCS", 1000, false, "S-1"));
        long tea = session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new("Tea", "CUP", null));
        long rice = session.CreateStagedProduct(b, y.LocationId, y.SettingsRevision, new("Rice", "KG", 6000, true, "S-1"));
        Check(session.SearchStagedProducts(a, x.LocationId).Count == 2 && session.SearchStagedProducts(b, y.LocationId).Single().Id == rice, "Catalogue business isolation");
        Check(session.SearchStagedProducts(a, x.LocationId, " s-1 ").Single().Id == samosa, "Scoped exact SKU");
        Check(session.SearchStagedProducts(a, x.LocationId, "sa").Single().Name == "Samosa", "Normalized prefix search");
        Check(session.SearchStagedProducts(a, x.LocationId, "", 1).Single().Id == samosa,
            "Bounded alphabetical listing");
        Check(session.SearchStagedProducts(a, x.LocationId, "S-1", 1).Single().Id == samosa,
            "Bounded exact code search");
        Check(session.SearchStagedProducts(a, x.LocationId, "%").Count == 0, "Literal wildcard search");
        Check(session.SearchStagedProducts(a, x.LocationId, "Tea").Single().SellingPricePaise is null, "Blank selling price remains NULL");
        Check(session.SearchStagedProducts(b, y.LocationId).Single().TrackStock, "Inventory enabled permits tracking");
        Reject<ArgumentException>(() => session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new("Bad", "KG", 6000, true)), "Inventory OFF rejects tracking");
        Reject<ArgumentException>(() => session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new("Bad", "XYZ", 100)), "Unknown base unit rejected");
        Reject<ArgumentException>(() => session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new(" ", "PCS", 100)), "Missing name rejected");
        Reject<ArgumentOutOfRangeException>(() => session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new("Bad", "PCS", 0)), "Zero price rejected");
        Reject<SqliteException>(() => session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new("Duplicate", "BOX", 100, false, "s-1")), "Duplicate scoped SKU rollback");
        using var db = LocalDatabase.Open(path);
        Check(Scalar("SELECT COUNT(*) FROM Products;") == 3 && Scalar("SELECT COUNT(*) FROM BusinessProducts;") == 3 &&
            Scalar("SELECT COUNT(*) FROM ProductUnits WHERE IsBase=1 AND Numerator=1 AND Denominator=1;") == 3, "Atomic identity listing and base unit");
        Check(Scalar("SELECT COUNT(*) FROM Units WHERE Code='BOX';") == 0, "Duplicate rollback leaves no extra unit");
        Check(session.UpdateStagedPrice(a, x.LocationId, x.SettingsRevision, tea, 0, 1500) == 1, "Price edit increments revision");
        Check(session.SearchStagedProducts(a, x.LocationId, "Tea").Single().SellingPricePaise == 1500, "Price edit persisted");
        Reject<InvalidOperationException>(() => session.UpdateStagedPrice(a, x.LocationId, x.SettingsRevision, tea, 0, 2000), "Stale price edit denied");
        Reject<InvalidOperationException>(() => session.UpdateStagedPrice(a, x.LocationId, x.SettingsRevision, rice, 0, 2000), "Cross-business price edit denied");
        Check(session.SearchStagedProducts(b, y.LocationId).Single().SellingPricePaise == 6000, "Other business price unchanged");
        Execute($"UPDATE Businesses SET SettingsRevision=SettingsRevision+1 WHERE Id={a};");
        Reject<InvalidOperationException>(() => session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new("Stale", "PCS", 100)), "Stale settings revision denied");
        using (var other = OwnerAccess.SignIn(path, "other", pw))
        {
            var z = other.ListBusinesses().Single();
            Check(z.BusinessId == c && other.SearchStagedProducts(c, z.LocationId).Count == 0, "Unrelated catalogue empty");
            Reject<UnauthorizedAccessException>(() => other.SearchStagedProducts(a, x.LocationId), "Unrelated owner scope denied");
        }
        Execute($"UPDATE Businesses SET SetupComplete=1 WHERE Id={b};");
        Reject<InvalidOperationException>(() => session.CreateStagedProduct(b, y.LocationId, y.SettingsRevision, new("Live", "PCS", 100)), "Completed business staging denied");
        Execute("UPDATE InstallationSettings SET SetupComplete=1;");
        Reject<UnauthorizedAccessException>(() => session.SearchStagedProducts(a, x.LocationId), "Completed installation staging denied");
        Execute("UPDATE InstallationSettings SET SetupComplete=0;");
        Execute($"UPDATE BusinessUsers SET Active=0 WHERE BusinessId={a};");
        Reject<UnauthorizedAccessException>(() => session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision + 1, new("Revoked", "PCS", 100)), "Revoked owner cannot stage product");
        Check(Scalar("SELECT COUNT(*) FROM Documents;") == 0 && Scalar("SELECT COUNT(*) FROM Payments;") == 0 &&
            Scalar("SELECT COUNT(*) FROM StockBalances;") == 0 && Scalar("SELECT COUNT(*) FROM StockMovements;") == 0, "Catalogue never posts financial or stock records");
        Check(Scalar("SELECT COUNT(*) FROM AuditEvents WHERE Action IN ('StageProduct','StageProductPrice');") == 4, "Catalogue audit atomic");
        using var check = db.CreateCommand(); check.CommandText = "PRAGMA foreign_key_check;";
        Check(check.ExecuteScalar() is null, "Catalogue foreign keys");
        QuantityConversionTests.Run();
        CategoryProductTests(folder);
        AlternateUnitTests(folder);
        DynamicUnitTests(folder);
        BarcodeTests(folder);
        UnitBarcodeTests(folder);
        UnitPriceTests(folder);
        BillingOnlyPostingTests(folder);
        LicensedCheckoutTests(folder);
        InventorySaleTests(folder);
        IndependentModuleTests(folder);
        IncomingStockTests(folder);
        PartyIdentityTests(folder);
        PartyLedgerTests(folder);
        StandaloneKhataTests(folder);
        ProductApplicationTests(folder);
        void Execute(string sql) { using var cmd = db.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
        long Scalar(string sql) { using var cmd = db.CreateCommand(); cmd.CommandText = sql; return Convert.ToInt64(cmd.ExecuteScalar()); }
    }
    private static void CategoryProductTests(string folder)
    {
        string data = Path.Combine(folder, "category-photo-data");
        string backups = Path.Combine(folder, "category-photo-backups");
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(backups);
        string path = Path.Combine(data, "category-products.db");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long a = DeveloperSetup.StageBusiness(path, "developer", dev, "Kirana", "Retail", ShopProfile.FullRetail, "owner", "Owner", pw);
        long b = DeveloperSetup.StageBusiness(path, "developer", dev, "Other", "Retail", ShopProfile.FullRetail, "owner", "", pw, true);
        using var session = OwnerAccess.SignIn(path, "owner", pw);
        var x = session.ListBusinesses().Single(s => s.BusinessId == a);
        var y = session.ListBusinesses().Single(s => s.BusinessId == b);
        long dal = session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision,
            new("Arhar special", "KG", 14000, true, CategoryPath: ["Ration", "Dal", "Arhar"], Brand: "Local"));
        long second = session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision,
            new("Arhar medium", "KG", 13000, true, CategoryPath: ["ration", "DAL", "Arhar"]));
        var products = session.SearchStagedProducts(a, x.LocationId);
        var first = products.Single(p => p.Id == dal);
        Check(first.CategoryId.HasValue && first.Brand == "Local" &&
            products.Single(p => p.Id == second).CategoryId == first.CategoryId, "Category path reused and brand persisted");
        long other = session.CreateStagedProduct(b, y.LocationId, y.SettingsRevision,
            new("Arhar", "KG", 14000, CategoryPath: ["Ration", "Dal", "Arhar"]));
        Check(session.SearchStagedProducts(b, y.LocationId).Single(p => p.Id == other).CategoryId != first.CategoryId,
            "Category path isolated per business");
        Reject<ArgumentException>(() => session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision,
            new("Bad", "KG", 100, CategoryPath: ["New group", "Dal"])), "Existing category cannot move to another parent");
        Reject<ArgumentException>(() => session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision,
            new("Bad", "KG", 100, CategoryPath: ["", "Dal"])), "Missing parent rejected");
        using var db = LocalDatabase.Open(path);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Categories;";
        Check(Convert.ToInt64(cmd.ExecuteScalar()) == 6, "Category path creation is atomic and failed parent creation rolled back");
        cmd.CommandText = "SELECT COUNT(*) FROM Documents;";
        Check(Convert.ToInt64(cmd.ExecuteScalar()) == 0, "Classification does not post invoices");
        var masters = session.ReadCategoryMaster(a, x.LocationId);
        Check(masters.Count == 3 && masters.Single(r => r.Id == first.CategoryId).ProductCount == 2,
            "Category master shows direct product counts");
        var root = masters.Single(r => r.Depth == 1);
        Reject<ArgumentException>(() => session.SaveCategoryMaster(a, x.LocationId, x.SettingsRevision, root, null, root.Name, false),
            "Active children prevent deactivation");
        long emptyId = session.SaveCategoryMaster(a, x.LocationId, x.SettingsRevision, null, root.Id, "Spices", true);
        var empty = session.ReadCategoryMaster(a, x.LocationId).Single(r => r.Id == emptyId);
        Check(session.SaveCategoryMaster(a, x.LocationId, x.SettingsRevision, empty, root.Id, "Masala", false) == emptyId,
            "Unused category may be renamed and deactivated");
        Reject<InvalidOperationException>(() => session.SaveCategoryMaster(a, x.LocationId, x.SettingsRevision, empty, root.Id, "Stale", true),
            "Stale category edit rejected");
        var foreign = session.ReadCategoryMaster(b, y.LocationId).Single(r => r.Depth == 1);
        Reject<ArgumentException>(() => session.SaveCategoryMaster(a, x.LocationId, x.SettingsRevision, null, foreign.Id, "Other child", true),
            "Cross-business category parent rejected");
        byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVQIHWP4z8DwHwAFgAI/ScLbtAAAAABJRU5ErkJggg==");
        Check(session.ReadMasterImage(a, x.LocationId, MasterImageKind.Category, root.Id) is null, "Legacy database photo lookup");
        Reject<ArgumentException>(() => session.SaveMasterImage(a, x.LocationId, x.SettingsRevision, MasterImageKind.Category, foreign.Id, png),
            "Cross-business photo target denied");
        Reject<ArgumentException>(() => session.SaveMasterImage(a, x.LocationId, x.SettingsRevision, MasterImageKind.Category, root.Id, new byte[10]),
            "Invalid image header rejected");
        Check(session.SaveMasterImage(a, x.LocationId, x.SettingsRevision, MasterImageKind.Category, root.Id, png) &&
            session.ReadMasterImage(a, x.LocationId, MasterImageKind.Category, root.Id)!.SequenceEqual(png),
            "Authorized category photo persisted after additive upgrade");
        Check(session.SaveMasterImage(a, x.LocationId, x.SettingsRevision, MasterImageKind.Product, dal, png) &&
            session.ReadMasterImage(a, x.LocationId, MasterImageKind.Product, dal)!.SequenceEqual(png),
            "Product photo persisted");
        Check(session.SaveMasterImage(a, x.LocationId, x.SettingsRevision, MasterImageKind.Category, root.Id, null) &&
            session.ReadMasterImage(a, x.LocationId, MasterImageKind.Category, root.Id) is null, "Photo removal does not delete category");
        session.SaveMasterImage(a, x.LocationId, x.SettingsRevision, MasterImageKind.Category, root.Id, png);
        var landing = session.ReadPosCatalogue(a, x.LocationId, null, "", 0, 0);
        Check(landing.Categories.Single(c => c.Id == root.Id).Photo!.SequenceEqual(png), "POS group photo read");
        session.SaveMasterImage(a, x.LocationId, x.SettingsRevision, MasterImageKind.Category, root.Id, null);
        var browse = session.ReadPosCatalogue(a, x.LocationId, root.Id, "", 0, 0);
        Check(browse.Items.Count == 2 && browse.Categories.Count == 1 &&
            browse.Items.Single(p => p.Product.Id == dal).Photo!.SequenceEqual(png), "POS descendant browse and product photo");
        var filtered = session.ReadPosCatalogue(a, x.LocationId, root.Id, "", 0, 0, "local");
        Check(filtered.Items.Count == 1 && filtered.Items[0].Product.Id == dal &&
            filtered.Brands.Contains("Local") && filtered.Hierarchy.Count == 3,
            "Combined category and brand browse");
        Check(session.ReadPosCatalogue(a, x.LocationId, root.Id, "", 0, 0, "").Items.Single().Product.Id == second,
            "Unbranded product filter");
        var favourites = session.ReadPosCatalogue(a, x.LocationId, null, "", 0, 0, favouriteIds: [dal, other]);
        Check(favourites.Items.Count == 1 && favourites.Items[0].Product.Id == dal,
            "Favourites scoped to business; foreign product excluded");
        Check(session.ReadPosCatalogue(a, x.LocationId, null, "", 0, 0, favouriteIds: []).Items.Count == 0,
            "Empty favourites returns no products");
        Check(session.ReadPosCatalogue(a, x.LocationId, null, "medium", 0, 0, favouriteIds: [dal]).Items.Single().Product.Id == second,
            "Search remains global from favourites");
        var global = session.ReadPosCatalogue(a, x.LocationId, 0, "Arhar", 0, 0, "Other brand");
        Check(global.Items.Count == 2, "POS search is global even in uncategorized view");
        Check(session.ReadPosCatalogue(a, x.LocationId, null, "medium arhar", 0, 0).Items.Single().Product.Id == second,
            "POS multi-token search in any order");
        Check(session.ReadPosCatalogue(a, x.LocationId, null, "तूर local", 0, 0).Items.Single().Product.Id == dal,
            "POS Hindi synonym and brand token");
        Check(session.ReadPosCatalogue(a, x.LocationId, 0, "", 0, 0).Brands.Count == 0,
            "POS brands scoped to category");
        Check(session.ReadPosCatalogue(a, x.LocationId, null, "", 0, 0, popular: true).Items.Count == 2,
            "No sales history falls back to existing catalogue");
        Reject<ArgumentException>(() => session.ReadPosCatalogue(a, x.LocationId, foreign.Id, "", 0, 0),
            "POS rejects cross-business category");
        Check(session.ReadPosCatalogue(b, y.LocationId, foreign.Id, "", 0, 0).Items.Single().Photo is null,
            "POS photo business isolation");
        for (int i = 0; i < 26; i++)
            session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new("Browse " + i.ToString("D2"), "PCS", 100));
        var page1 = session.ReadPosCatalogue(a, x.LocationId, 0, "", 0, 0);
        var page2 = session.ReadPosCatalogue(a, x.LocationId, 0, "", 0, 24);
        Check(page1.Items.Count == 24 && page1.MoreProducts && page2.Items.Count == 2 && !page2.MoreProducts &&
            !page1.Items.Select(p => p.Product.Id).Intersect(page2.Items.Select(p => p.Product.Id)).Any(),
            "POS pages cover uncategorized products without truncation or duplication");
        string package = Path.Combine(backups, "category-photo.blbackup");
        LocalBackup.Create(path, package, "Synthetic-Photo-Backup-123");
        LocalBackup.InspectWithMetadata(package, data, "Synthetic-Photo-Backup-123", (snapshot, _) =>
        {
            using var restored = LocalDatabase.Open(snapshot);
            using var check = restored.CreateCommand();
            check.CommandText = "SELECT Content FROM MasterImages WHERE Kind='Product';";
            Check(check.ExecuteScalar() is byte[] bytes && bytes.SequenceEqual(png), "Encrypted backup retains photo bytes");
        });
    }

    private static void AlternateUnitTests(string folder)
    {
        string path = Path.Combine(folder, "alternate-units.db");
        const string dev = "Synthetic-Developer-123";
        const string pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long a = DeveloperSetup.StageBusiness(path, "developer", dev, "Kirana", "Retail",
            ShopProfile.BillingOnly, "owner", "Owner", pw);
        long b = DeveloperSetup.StageBusiness(path, "developer", dev, "Other shop", "Retail",
            ShopProfile.FullRetail, "owner", "", pw, true);
        using var session = OwnerAccess.SignIn(path, "owner", pw);
        var x = session.ListBusinesses().Single(row => row.BusinessId == a);
        var y = session.ListBusinesses().Single(row => row.BusinessId == b);

        long rice = session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision,
            new("Rice", "KG", 6000, AlternateUnits:
                [new("BAG", 50), new("BAG", 25), new("QTL", 100), new("G", 2, 2000)]));
        var units = session.ReadStagedProductUnits(a, x.LocationId, rice);
        Check(units.Count == 5 && units[0] is { UnitCode: "KG", IsBase: true } &&
            units.Any(unit => unit is { UnitCode: "G", Numerator: 1, Denominator: 1000 }) &&
            units.Any(unit => unit is { UnitCode: "BAG", Numerator: 50, Denominator: 1 }) &&
            units.Any(unit => unit is { UnitCode: "BAG", Numerator: 25, Denominator: 1 }) &&
            units.Select(unit => unit.Id).Distinct().Count() == 5 &&
            units.Any(unit => unit is { UnitCode: "QTL", Numerator: 100, Denominator: 1 }),
            "Billing-only product stores exact reduced alternate factors");

        long item = session.CreateStagedProduct(b, y.LocationId, y.SettingsRevision,
            new("Item", "PCS", 1000, true, AlternateUnits: [new("BOX", 12)]));
        Check(session.ReadStagedProductUnits(b, y.LocationId, item).Any(unit =>
            unit is { UnitCode: "BOX", Numerator: 12 }), "Product-specific packaging");
        Reject<InvalidOperationException>(() => session.ReadStagedProductUnits(b, y.LocationId, rice),
            "Cross-business unit read denied");

        foreach (var draft in new AlternateUnitDraft[]
        {
            new("LTR", 1), new("G", 1, 100), new("KG", 1), new("BAG", 0),
            new("BAG", 1, 2000), new("XYZ", 1), new("DOZEN", 12)
        })
        {
            Reject<ArgumentException>(() => session.CreateStagedProduct(a, x.LocationId,
                x.SettingsRevision, new("Invalid", "KG", 100, AlternateUnits: [draft])),
                "Invalid alternate factor rejected: " + draft.UnitCode);
        }

        Reject<ArgumentException>(() => session.CreateStagedProduct(b, y.LocationId, y.SettingsRevision,
            new("Invalid count", "PCS", 100, AlternateUnits: [new("BOX", 3, 2)])),
            "Indivisible count conversion rejected");
        Reject<ArgumentException>(() => session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision,
            new("Duplicate unit", "KG", 100, AlternateUnits: [new("BAG", 25), new("bag", 50, 2)])),
            "Duplicate alternate unit rejected");

        using var db = LocalDatabase.Open(path);
        using (var trigger = db.CreateCommand())
        {
            trigger.CommandText = """
                CREATE TRIGGER FailAlternateInsert BEFORE INSERT ON ProductUnits
                WHEN NEW.IsBase=0 BEGIN SELECT RAISE(ABORT,'Synthetic alternate failure'); END;
                """;
            trigger.ExecuteNonQuery();
        }

        Reject<SqliteException>(() => session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision,
            new("Rollback", "KG", 100, AlternateUnits: [new("PACK", 2)])),
            "Alternate insertion failure rolls back product");
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT (SELECT COUNT(*) FROM Products)=2
                AND (SELECT COUNT(*) FROM BusinessProducts)=2
                AND (SELECT COUNT(*) FROM ProductUnits)=7
                AND NOT EXISTS(SELECT 1 FROM Units WHERE Code='PACK')
                AND (SELECT COUNT(*) FROM AuditEvents WHERE Action='StageProduct')=2
                AND NOT EXISTS(SELECT 1 FROM StockBalances)
                AND NOT EXISTS(SELECT 1 FROM Documents);
            """;
        Check(Convert.ToInt64(command.ExecuteScalar()) == 1,
            "Alternate unit failure leaves no partial product, unit, audit or stock");

        command.CommandText = "DROP TRIGGER FailAlternateInsert;";
        command.ExecuteNonQuery();
        var oldBag = units.Single(u => u.UnitCode == "BAG" && u.Numerator == 50);
        var baseUnit = units.Single(u => u.IsBase);
        Reject<ArgumentException>(() => session.ChangeStagedProductUnits(a, x.LocationId, x.SettingsRevision,
            rice, 0, [new("BAG", 50, 2)]), "Existing equivalent factor rejected");
        Reject<ArgumentException>(() => session.ChangeStagedProductUnits(a, x.LocationId, x.SettingsRevision,
            rice, 0, [], baseUnit.Id), "Cannot retire base unit");
        Reject<InvalidOperationException>(() => session.ChangeStagedProductUnits(b, y.LocationId, y.SettingsRevision,
            rice, 0, [new("BAG", 75)]), "Cross-business unit mutation denied");
        Check(session.ChangeStagedProductUnits(a, x.LocationId, x.SettingsRevision, rice, 0,
            [new("BAG", 75)], oldBag.Id) == 1, "Atomic replacement increments product revision");
        var updated = session.ReadStagedProductUnits(a, x.LocationId, rice);
        Check(updated.All(u => u.Id != oldBag.Id) && updated.Any(u => u.UnitCode == "BAG" && u.Numerator == 75),
            "Replacement has new active identity");
        command.CommandText = $"SELECT COUNT(*) FROM ProductUnits WHERE Id={oldBag.Id} AND Active=0 AND Numerator=50;";
        Check(Convert.ToInt64(command.ExecuteScalar()) == 1, "Retired original conversion remains");
        Reject<InvalidOperationException>(() => session.ChangeStagedProductUnits(a, x.LocationId, x.SettingsRevision,
            rice, 0, [new("BAG", 100)]), "Stale unit revision denied");
        var currentBag = updated.Single(u => u.UnitCode == "BAG" && u.Numerator == 75);
        command.CommandText = $"INSERT INTO ProductCodes(BusinessId,BusinessProductId,ProductUnitId,CodeKey) VALUES({a},{rice},{currentBag.Id},'TEST-BAG75');";
        command.ExecuteNonQuery();
        Reject<InvalidOperationException>(() => session.ChangeStagedProductUnits(a, x.LocationId, x.SettingsRevision,
            rice, 1, [new("BAG", 100)], currentBag.Id), "Barcode-bound unit retirement rejected");
        command.CommandText = """
            CREATE TRIGGER FailAlternateEdit BEFORE INSERT ON ProductUnits
            WHEN NEW.IsBase=0 BEGIN SELECT RAISE(ABORT,'Synthetic alternate edit failure'); END;
            """;
        command.ExecuteNonQuery();
        var smallBag = updated.Single(u => u.UnitCode == "BAG" && u.Numerator == 25);
        Reject<SqliteException>(() => session.ChangeStagedProductUnits(a, x.LocationId, x.SettingsRevision,
            rice, 1, [new("PACK", 2)], smallBag.Id), "Replacement insertion failure rejected");
        Check(session.SearchStagedProducts(a, x.LocationId, "Rice").Single().Revision == 1 &&
            session.ReadStagedProductUnits(a, x.LocationId, rice).Any(u => u.Id == smallBag.Id),
            "Failed replacement rolls back revision and retirement");
        command.CommandText = """
            SELECT (SELECT COUNT(*) FROM AuditEvents WHERE Action='StageProductUnits')=1
                AND NOT EXISTS(SELECT 1 FROM Units WHERE Code='PACK')
                AND NOT EXISTS(SELECT 1 FROM Documents)
                AND NOT EXISTS(SELECT 1 FROM StockBalances);
            """;
        Check(Convert.ToInt64(command.ExecuteScalar()) == 1, "Unit edits are atomic catalogue-only changes");
    }

    private static void DynamicUnitTests(string folder)
    {
        string path = Path.Combine(folder, "dynamic-units.db");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long a = DeveloperSetup.StageBusiness(path, "developer", dev, "Hardware", "Retail",
            ShopProfile.BillingOnly, "owner", "Owner", pw);
        long b = DeveloperSetup.StageBusiness(path, "developer", dev, "Other", "Retail",
            ShopProfile.FullRetail, "owner", "", pw, true);
        using var session = OwnerAccess.SignIn(path, "owner", pw);
        var x = session.ListBusinesses().Single(row => row.BusinessId == a);
        var y = session.ListBusinesses().Single(row => row.BusinessId == b);
        Check(session.ReadStagedAvailableUnits(a, x.LocationId).All(u => u.Code != "ROLL"),
            "Unregistered package unavailable");
        Reject<ArgumentException>(() => DeveloperSetup.RegisterStagedPackageUnit(path,
            "developer", dev, "kg", "Fake kilogram"), "Standard unit code reserved");
        Reject<ArgumentException>(() => DeveloperSetup.RegisterStagedPackageUnit(path,
            "developer", dev, "BAD CODE", "Invalid"), "Invalid custom code rejected");
        Reject<UnauthorizedAccessException>(() => DeveloperSetup.RegisterStagedPackageUnit(path,
            "owner", pw, "ROLL", "Roll"), "Owner cannot change shared master");
        long roll = DeveloperSetup.RegisterStagedPackageUnit(path, "developer", dev, " roll ", "Roll");
        Check(roll > 0 && session.ReadStagedAvailableUnits(a, x.LocationId).Any(u =>
            u is { Code: "ROLL", Dimension: "Package", TicksPerUnit: 1 }),
            "Registered package available without rebuilding application");
        Reject<SqliteException>(() => DeveloperSetup.RegisterStagedPackageUnit(path,
            "developer", dev, "ROLL", "Different name"), "Duplicate custom code rejected");
        long wire = session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision,
            new("Wire", "MTR", 2000, AlternateUnits: [new("ROLL", 90)]));
        long cable = session.CreateStagedProduct(b, y.LocationId, y.SettingsRevision,
            new("Cable", "MTR", 3000, true));
        Check(session.ChangeStagedProductUnits(b, y.LocationId, y.SettingsRevision,
            cable, 0, [new("ROLL", 100)]) == 1, "Registered package usable on existing product");
        Check(session.ReadStagedProductUnits(a, x.LocationId, wire).Any(u =>
            u is { UnitCode: "ROLL", Numerator: 90 }) &&
            session.ReadStagedProductUnits(b, y.LocationId, cable).Any(u =>
            u is { UnitCode: "ROLL", Numerator: 100 }), "Custom packaging factors remain product-specific");
        Reject<ArgumentException>(() => session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision,
            new("Invalid", "ROLL", 100)), "Custom package cannot be a base unit");
        using var db = LocalDatabase.Open(path);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM AuditEvents WHERE Action='StagePackageUnit';";
        Check(Convert.ToInt64(cmd.ExecuteScalar()) == 1, "Custom master audit atomic");
        cmd.CommandText = "UPDATE InstallationSettings SET SetupComplete=1;";
        cmd.ExecuteNonQuery();
        Reject<InvalidOperationException>(() => DeveloperSetup.RegisterStagedPackageUnit(path,
            "developer", dev, "CRATE", "Crate"), "Completed installation cannot stage shared unit");
    }

    private static void ProductApplicationTests(string folder)
    {
        var unit = OwnerPreviewSession.StandardUnits.Single(u => u.Code == "PCS");
        Check(ProductApplicationService.ValidateDraft(true, "", unit, "", "1").Field == ProductField.Name,
            "Shared product draft rejects missing name");
        Check(ProductApplicationService.ValidateDraft(true, "Item", null, "", "1").Field == ProductField.Unit,
            "Shared product draft rejects missing unit");
        Check(ProductApplicationService.ValidateDraft(true, "Item", unit, "4006381333932", "1").Field == ProductField.Barcode,
            "Shared product draft rejects invalid GTIN");
        foreach (string invalid in new[] { "0", "-1", "1.001", "1000000000.01", "abc" })
            Check(ProductApplicationService.ValidateDraft(false, "", null, "", invalid).Field == ProductField.Price,
                "Shared price validation rejects " + invalid);
        var blank = ProductApplicationService.ValidateDraft(true, "Item", unit, "", "");
        Check(blank.IsValid && blank.PricePaise is null, "Shared optional price");
        var amount = ProductApplicationService.ValidateDraft(true, "Item", unit, "", "12.34");
        Check(amount.IsValid && amount.PricePaise == 1234 && ProductApplicationService.FormatPrice(1234) == "12.34",
            "Shared integer paise conversion");

        string path = Path.Combine(folder, "product-application.db");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        DeveloperSetup.StageBusiness(path, "developer", dev, "Test Shop", "Retail",
            ShopProfile.BillingOnly, "owner", "Owner", pw);
        using var session = OwnerAccess.SignIn(path, "owner", pw);
        var scope = session.ListBusinesses().Single();
        var input = new NewStagedProduct("Item", "PCS", 1234, false, "ITEM");
        var saved = ProductApplicationService.Save(session, scope, input, null, 1234);
        Check(saved.Succeeded && saved.Value > 0, "Shared product save returns typed success");
        var duplicate = ProductApplicationService.Save(session, scope, input, null, 1234);
        Check(!duplicate.Succeeded && duplicate.Error == ProductOperationError.Constraint,
            "Shared duplicate error does not leak SQLite exception");
        var search = ProductApplicationService.Search(session, scope, "ITEM");
        Check(search.Succeeded && search.Value.Single().Id == saved.Value, "Shared search returns persisted product");
        var existing = search.Value.Single();
        Check(ProductApplicationService.Save(session, scope, null, existing, 1500).Succeeded,
            "Shared selling price update");
        Check(!ProductApplicationService.Save(session, scope, null, existing, 2000).Succeeded,
            "Shared stale revision rejected");
        session.Dispose();
        Check(ProductApplicationService.Search(session, scope, "").Error == ProductOperationError.AccessDenied,
            "Shared search rejects closed session");
    }

    private static void StandaloneKhataTests(string folder)
    {
        string path = Path.Combine(folder, "standalone-khata.db");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long business = DeveloperSetup.StageBusiness(path, "developer", dev, "Khata only", "Retail",
            ShopProfile.CustomerOnly, "owner", "Owner", pw);
        using var session = OwnerAccess.SignIn(path, "owner", pw);
        var staged = session.ListBusinesses().Single();
        DeveloperSetup.SaveStagedModules(path, "developer", dev, business, staged.SettingsRevision,
            ShopModules.Customer | ShopModules.CustomerCredit, "owner", pw);
        staged = session.ListBusinesses().Single();
        long party = session.CreateStagedParty(business, staged.LocationId, staged.SettingsRevision,
            new("Customer", PartyTradingRole.Customer, "5550101"));
        using var db = LocalDatabase.Open(path);
        using var cmd = db.CreateCommand();
        void Execute(string sql) { cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
        long Count(string sql) { cmd.CommandText = sql; return Convert.ToInt64(cmd.ExecuteScalar()); }
        Execute("UPDATE InstallationSettings SET SetupComplete=1; UPDATE Businesses SET SetupComplete=1;");
        var scope = session.ListBusinesses().Single();
        string key = Guid.NewGuid().ToString("N");
        long debt = KhataService.Post(path, scope, party, key, 50000, "Existing customer debt");
        Check(debt == KhataService.Post(path, scope, party, key, 50000, "Existing customer debt") &&
            PartyLedgerService.Read(path, scope, party).ReceivablePaise == 50000 &&
            Count("SELECT COUNT(*) FROM Documents;") == 0 && Count("SELECT COUNT(*) FROM Payments;") == 0,
            "Standalone debt without invoices, stock or fictitious receipt");
        string receiptKey = Guid.NewGuid().ToString("N");
        long Receive() => KhataService.Post(path, scope, party, receiptKey, 20000, "Cash received",
            debtId: debt, expectedOutstanding: 50000, method: "Cash");
        Execute("""
            CREATE TRIGGER TestRejectKhata BEFORE INSERT ON AuditEvents
            WHEN NEW.Action='CollectKhata' BEGIN SELECT RAISE(ABORT,'Synthetic khata failure'); END;
            """);
        Reject<SqliteException>(() => Receive(), "Khata payment rollback");
        Check(Count("SELECT COUNT(*) FROM Payments;") == 0, "Failed khata settlement creates no payment");
        Execute("DROP TRIGGER TestRejectKhata;");
        long receipt = Receive();
        Check(receipt == Receive() && PartyLedgerService.Read(path, scope, party).ReceivablePaise == 30000 &&
            Count("SELECT COUNT(*) FROM Payments;") == 1 && Count("SELECT COUNT(*) FROM PaymentAllocations;") == 0,
            "Collection posts one linked payment and reduces combined ledger");
        Reject<InvalidOperationException>(() => KhataService.Post(path, scope, party, Guid.NewGuid().ToString("N"),
            10000, "Stale amount", debtId: debt, expectedOutstanding: 50000, method: "Cash"), "Stale debt denied");
        Reject<ArgumentException>(() => KhataService.Post(path, scope, party, Guid.NewGuid().ToString("N"),
            40000, "Overpayment", debtId: debt, expectedOutstanding: 30000, method: "Cash"), "Overpayment denied");
        KhataService.Post(path, scope, party, Guid.NewGuid().ToString("N"), 30000, "UPI received",
            debtId: debt, expectedOutstanding: 30000, method: "UPI", upiConfirmed: true);
        Check(PartyLedgerService.Read(path, scope, party).ReceivablePaise == 0 &&
            Count("SELECT COUNT(*) FROM Documents;") == 0 && Count("SELECT COUNT(*) FROM StockMovements;") == 0,
            "Standalone customer khata settles in full");
        cmd.CommandText = "PRAGMA foreign_key_check;";
        Check(cmd.ExecuteScalar() is null, "Khata foreign keys");
    }

    private static void PartyLedgerTests(string folder)
    {
        string path = Path.Combine(folder, "party-ledger.db");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long a = DeveloperSetup.StageBusiness(path, "developer", dev, "Trading", "Retail",
            ShopProfile.FullRetail, "owner", "Owner", pw);
        long b = DeveloperSetup.StageBusiness(path, "developer", dev, "Other", "Retail",
            ShopProfile.PurchaseOnly, "owner", "", pw, true);
        using var session = OwnerAccess.SignIn(path, "owner", pw);
        var x = session.ListBusinesses().Single(v => v.BusinessId == a);
        var y = session.ListBusinesses().Single(v => v.BusinessId == b);
        DeveloperSetup.SaveStagedModules(path, "developer", dev, a, x.SettingsRevision,
            ShopModules.Billing | ShopModules.Purchase | ShopModules.Customer | ShopModules.CustomerCredit |
            ShopModules.Supplier | ShopModules.SupplierPayables, "owner", pw);
        x = session.ListBusinesses().Single(v => v.BusinessId == a);
        long party = session.CreateStagedParty(a, x.LocationId, x.SettingsRevision,
            new("Trader", PartyTradingRole.Both, "5550100"));
        var contact = session.SearchStagedParties(a, x.LocationId).Single(p => p.Id == party);
        Check(session.SetStagedCreditLimit(a, x.LocationId, x.SettingsRevision, party, contact.Revision,
            100000, "Approved test credit limit") == contact.Revision + 1, "Owner sets audited credit limit");
        Reject<InvalidOperationException>(() => session.SetStagedCreditLimit(a, x.LocationId, x.SettingsRevision,
            party, contact.Revision, 200000, "Stale revision rejected"), "Credit policy revision checked");
        long item = session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new("Rice", "KG", 10000));
        var product = session.ReadPosPreviewProduct(a, x.LocationId, item);
        var unit = product.Units.Single(u => u.IsBase);
        var cart = new PosPreviewCart();
        cart.Add(product.Select(unit.Id), 10000);
        var input = new ReceiptInput(item, product.Revision, unit.Id, 10000, 7000);
        using var db = LocalDatabase.Open(path);
        using var cmd = db.CreateCommand();
        void Execute(string sql) { cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
        Execute("UPDATE InstallationSettings SET SetupComplete=1; UPDATE Businesses SET SetupComplete=1;");
        string saleKey = Guid.NewGuid().ToString("N");
        var sale = SaleWriter.Post(path, x, saleKey, cart.Lines, 100000, 100000, 0, 100000, false, party);
        string purchaseKey = Guid.NewGuid().ToString("N");
        IncomingReceipt Purchase() => IncomingStockWriter.PostPurchase(path, x, purchaseKey, [input],
            70000, party, "INV-1", 20000, 0, false, credit: true);
        var invoice = Purchase();
        Check(Purchase() == invoice, "Credit purchase replay does not duplicate liability");
        var ledger = PartyLedgerService.Read(path, x, party);
        Check(ledger.ReceivablePaise == 0 && ledger.PayablePaise == 50000 &&
            ledger.Invoices.Count == 2 && ledger.Invoices.Single(i => i.Id == sale.Id).Balance.PaymentStatus == "Paid",
            "One party has independent customer and supplier invoices");
        string key = Guid.NewGuid().ToString("N");
        PartyPaymentReceipt Pay() => PartyLedgerService.Pay(path, x, party, invoice.Id, key, 20000, 50000, "UPI", true);
        Execute("""
            CREATE TRIGGER TestRejectPartyPayment BEFORE INSERT ON AuditEvents
            WHEN NEW.Action='PaySupplier' BEGIN SELECT RAISE(ABORT,'Synthetic ledger failure'); END;
            """);
        Reject<SqliteException>(() => Pay(), "Late payment failure rolls back allocation");
        Check(PartyLedgerService.Read(path, x, party).PayablePaise == 50000, "Liability unchanged after failure");
        Execute("DROP TRIGGER TestRejectPartyPayment;");
        var payment = Pay();
        Check(Pay() == payment && PartyLedgerService.Read(path, x, party).PayablePaise == 30000,
            "Supplier payment posts once");
        Reject<InvalidOperationException>(() => PartyLedgerService.Pay(path, x, party, invoice.Id,
            Guid.NewGuid().ToString("N"), 10000, 50000, "Cash", false), "Stale outstanding rejected");
        Reject<ArgumentException>(() => PartyLedgerService.Pay(path, x, party, invoice.Id,
            Guid.NewGuid().ToString("N"), 10000, 30000, "UPI", false), "Unconfirmed UPI rejected");
        Reject<ArgumentException>(() => PartyLedgerService.Read(path, y, party), "Cross-business ledger denied");
        PartyLedgerService.Pay(path, x, party, invoice.Id, Guid.NewGuid().ToString("N"), 30000, 30000, "Cash", false);
        Check(PartyLedgerService.Read(path, x, party).PayablePaise == 0, "Supplier fully settled");
        Reject<InvalidOperationException>(() => PartyLedgerService.Pay(path, x, party, invoice.Id,
            Guid.NewGuid().ToString("N"), 1, 1, "Cash", false), "Paid invoice cannot be overpaid");
        var today = BusinessDate.FromUtc(DateTime.UtcNow, "India Standard Time");
        var due = today.AddDays(30);
        SaleReceipt Credit(string request, long cash = 0, long upi = 0, DateOnly? date = null, long? customer = null)
            => SaleWriter.Post(path, x, request, cart.Lines, 100000, cash, upi, cash, upi > 0, customer ?? party, date ?? due);
        Reject<ArgumentException>(() => Credit(Guid.NewGuid().ToString("N"), date: today.AddDays(-1)),
            "Past credit due date rejected");
        Reject<ArgumentException>(() => Credit(Guid.NewGuid().ToString("N"), date: today.AddDays(366)),
            "Credit beyond 365 days rejected");
        Reject<InvalidOperationException>(() => SaleWriter.Post(path, x, Guid.NewGuid().ToString("N"),
            cart.Lines, 100000, 0, 0, 0, false, dueDate: due), "Anonymous credit rejected");
        Reject<ArgumentException>(() => SaleWriter.Post(path, x, Guid.NewGuid().ToString("N"),
            cart.Lines, 100000, 0, 0, 0, false, party), "Explicit credit due date required");
        string creditKey = Guid.NewGuid().ToString("N");
        var creditSale = Credit(creditKey);
        Check(Credit(creditKey) == creditSale, "Actual credit sale replays without consuming credit twice");
        Reject<InvalidOperationException>(() => Credit(Guid.NewGuid().ToString("N"), cash: 99999),
            "Credit limit includes existing outstanding");
        PartyLedgerService.Pay(path, x, party, creditSale.Id, Guid.NewGuid().ToString("N"),
            40000, 100000, "Cash", false);
        ledger = PartyLedgerService.Read(path, x, party);
        Check(ledger.ReceivablePaise == 60000 && ledger.PayablePaise == 0 &&
            ledger.Invoices.Single(i => i.Id == creditSale.Id).Balance.PaymentStatus == "Partial" &&
            ledger.Invoices.Single(i => i.Id == creditSale.Id).CreditDueDate == due.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            "Actual customer collection restores available credit and due date is preserved");
        var mixed = Credit(Guid.NewGuid().ToString("N"), cash: 30000, upi: 30000);
        Check(PartyLedgerService.Read(path, x, party).ReceivablePaise == 100000 &&
            PartyLedgerService.Read(path, x, party).Invoices.Single(i => i.Id == mixed.Id).PaidPaise == 60000,
            "Mixed cash UPI and credit reaches exact limit");
        Reject<InvalidOperationException>(() => Credit(Guid.NewGuid().ToString("N"), cash: 99999),
            "Additional credit beyond limit blocked");
        using (var transaction = db.BeginTransaction(deferred: false))
        {
            Reject<InvalidOperationException>(() => CustomerCreditPolicy.Validate(db, transaction, x, party, 1,
                due.AddDays(1), due.AddDays(2)), "Overdue debt blocks further credit");
        }
        bool licenceValid = true;
        using var operational = OwnerAccess.SignIn(path, "owner", pw, () => licenceValid);
        var live = operational.ListBusinesses().Single(v => v.BusinessId == a);
        var current = operational.SearchStagedParties(a, live.LocationId).Single(p => p.Id == party);
        Reject<UnauthorizedAccessException>(() => session.CreateStagedParty(a, x.LocationId, x.SettingsRevision,
            new("Preview customer", PartyTradingRole.Customer)), "Public preview cannot create operational contacts");
        licenceValid = false;
        Reject<UnauthorizedAccessException>(() => operational.UpdateStagedParty(a, live.LocationId, live.SettingsRevision,
            party, current.Revision, new("Trader renamed", PartyTradingRole.Both, "5550102")),
            "Invalid licence blocks operational contact edits");
        licenceValid = true;
        long liveCustomer = operational.CreateStagedParty(a, live.LocationId, live.SettingsRevision,
            new("New customer", PartyTradingRole.Customer));
        long liveSupplier = operational.CreateStagedParty(a, live.LocationId, live.SettingsRevision,
            new("New supplier", PartyTradingRole.Supplier, "5550103"));
        Check(operational.SearchStagedParties(a, live.LocationId, "New customer").Single().Id == liveCustomer &&
            operational.SearchStagedParties(a, live.LocationId, "New supplier").Single().Id == liveSupplier,
            "Create customers and suppliers after live invoices");
        Check(operational.UpdateStagedParty(a, live.LocationId, live.SettingsRevision,
            party, current.Revision, new("Trader renamed", PartyTradingRole.Both, "5550102")) == party,
            "Update operational contact without changing identity");
        var renamed = operational.SearchStagedParties(a, live.LocationId, "Trader renamed").Single();
        Check(renamed.PublicId == current.PublicId && renamed.Revision == current.Revision + 1,
            "Operational contact identity and revision preserved");
        Reject<ArgumentException>(() => operational.UpdateStagedParty(a, live.LocationId, live.SettingsRevision,
            party, renamed.Revision, new("Trader renamed", PartyTradingRole.Customer, "5550102")),
            "Financial history prevents removing supplier role");
        Reject<ArgumentException>(() => operational.UpdateStagedParty(a, live.LocationId, live.SettingsRevision,
            party, renamed.Revision, new("Trader renamed", PartyTradingRole.Both, "5550102", Active: false)),
            "Financial history prevents disabling contact");
        Check(operational.SetStagedCreditLimit(a, live.LocationId, live.SettingsRevision,
            party, renamed.Revision, 150000, "Approved live credit limit") == renamed.Revision + 1,
            "Operational credit limit change audited");
        var unchangedLedger = PartyLedgerService.Read(path, live, party);
        Check(unchangedLedger.ReceivablePaise == 100000 && unchangedLedger.PayablePaise == 0 &&
            unchangedLedger.Invoices.Count == 4, "Contact changes preserve financial balances and invoices");
        cmd.CommandText = "PRAGMA foreign_key_check;";
        Check(cmd.ExecuteScalar() is null, "Party ledger foreign keys");
    }

    private static void PartyIdentityTests(string folder)
    {
        string path = Path.Combine(folder, "party-identity.db");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long a = DeveloperSetup.StageBusiness(path, "developer", dev, "A", "Retail",
            ShopProfile.FullRetail, "owner", "Owner", pw);
        long b = DeveloperSetup.StageBusiness(path, "developer", dev, "B", "Retail",
            ShopProfile.BillingOnly, "owner", "", pw, true);
        using var session = OwnerAccess.SignIn(path, "owner", pw);
        var x = session.ListBusinesses().Single(v => v.BusinessId == a);
        var y = session.ListBusinesses().Single(v => v.BusinessId == b);
        var owner = session.SearchStagedParties(a, x.LocationId).Single();
        var other = session.SearchStagedParties(b, y.LocationId).Single();
        Check(owner.IsOwner && owner.LinkedOwner && owner.TradingRole == PartyTradingRole.None &&
            other.IsOwner && owner.PublicId != other.PublicId && x.OwnerId == y.OwnerId,
            "One owner account, distinct scoped party contacts");
        var both = new PartyDraft("Owner", PartyTradingRole.Both, "5550100", null, "Shop");
        Check(session.UpdateStagedParty(a, x.LocationId, x.SettingsRevision, owner.Id, owner.Revision, both) == owner.Id,
            "Owner can be customer and supplier without duplicate contact");
        var saved = session.SearchStagedParties(a, x.LocationId).Single();
        Check(saved.IsOwner && saved.TradingRole == PartyTradingRole.Both &&
            saved.PublicId == owner.PublicId && saved.Revision == owner.Revision + 1,
            "Owner trading role changes preserve identity");
        Reject<InvalidOperationException>(() => session.UpdateStagedParty(a, x.LocationId, x.SettingsRevision,
            owner.Id, owner.Revision, both), "Stale contact revision denied");
        Reject<ArgumentException>(() => session.CreateStagedParty(b, y.LocationId, y.SettingsRevision, both),
            "Disabled contact modules reject writes");
        Reject<ArgumentException>(() => session.CreateStagedParty(a, x.LocationId, x.SettingsRevision,
            new("Fake owner", PartyTradingRole.None)), "Ordinary contact cannot create ownership");
        Reject<ArgumentException>(() => session.CreateStagedParty(a, x.LocationId, x.SettingsRevision,
            new("owner", PartyTradingRole.Supplier, "5550101")), "Duplicate supplier name denied");
        long customer = session.CreateStagedParty(a, x.LocationId, x.SettingsRevision,
            new("Owner", PartyTradingRole.Customer, "5550100"));
        Check(session.SearchStagedParties(a, x.LocationId, "5550100", limit: 1, offset: 1).Count == 1 &&
            session.SearchStagedParties(a, x.LocationId, "5550100", limit: 1, offset: 2).Count == 0,
            "Party search uses bounded stable pagination");
        Check(customer != owner.Id && session.SearchStagedParties(a, x.LocationId, "5550100").Count == 2,
            "Shared contact details never auto-merge");
        Reject<InvalidOperationException>(() => session.UpdateStagedParty(b, y.LocationId, y.SettingsRevision,
            customer, 0, new("Foreign", PartyTradingRole.None)), "Cross-business party edit denied");
        Check(session.SearchStagedParties(b, y.LocationId).Single() == other, "Other business contact unchanged");
        using var db = LocalDatabase.Open(path);
        using var cmd = db.CreateCommand();
        cmd.CommandText = $"UPDATE Parties SET OwnerUserId={x.OwnerId} WHERE Id={customer};";
        Reject<SqliteException>(() => cmd.ExecuteNonQuery(), "Contact cannot acquire ownership via SQL link edit");
        cmd.CommandText = $"UPDATE Businesses SET PublicId=lower(hex(randomblob(16))) WHERE Id={a};";
        Reject<SqliteException>(() => cmd.ExecuteNonQuery(), "Business public identity immutable");
        cmd.CommandText = $"UPDATE Parties SET PublicId=lower(hex(randomblob(16))) WHERE Id={owner.Id};";
        Reject<SqliteException>(() => cmd.ExecuteNonQuery(), "Party public identity immutable");
        cmd.CommandText = "PRAGMA foreign_key_check;";
        Check(cmd.ExecuteScalar() is null, "Party identity foreign keys");
    }

    private static void IncomingStockTests(string folder)
    {
        string path = Path.Combine(folder, "incoming-stock.db");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long a = DeveloperSetup.StageBusiness(path, "developer", dev, "Purchasing", "Retail",
            ShopProfile.PurchaseOnly, "owner", "Owner", pw);
        long b = DeveloperSetup.StageBusiness(path, "developer", dev, "Warehouse", "Retail",
            ShopProfile.InventoryOnly, "owner", "", pw, true);
        long c = DeveloperSetup.StageBusiness(path, "developer", dev, "Combined", "Retail",
            ShopProfile.PurchaseOnly, "owner", "", pw, true);
        using var session = OwnerAccess.SignIn(path, "owner", pw);
        var p = session.ListBusinesses().Single(x => x.BusinessId == a);
        var w = session.ListBusinesses().Single(x => x.BusinessId == b);
        var k = session.ListBusinesses().Single(x => x.BusinessId == c);
        DeveloperSetup.SaveStagedModules(path, "developer", dev, c, k.SettingsRevision,
            ShopModules.Purchase | ShopModules.Inventory | ShopModules.Supplier, "owner", pw);
        k = session.ListBusinesses().Single(x => x.BusinessId == c);
        ReceiptInput Create(OwnerBusinessPreview scope, bool track)
        {
            long id = session.CreateStagedProduct(scope.BusinessId, scope.LocationId, scope.SettingsRevision,
                new("Rice", "KG", null, track, AlternateUnits: [new("BAG", 50)]));
            var unit = session.ReadStagedProductUnits(scope.BusinessId, scope.LocationId, id).Single(u => !u.IsBase);
            var product = session.SearchStagedProducts(scope.BusinessId, scope.LocationId).Single();
            return new(id, product.Revision, unit.Id, 1, 200000);
        }
        var purchase = Create(p, false);
        var opening = Create(w, true);
        var combined = Create(k, true);
        long newStockId = session.CreateStagedProduct(w.BusinessId, w.LocationId, w.SettingsRevision,
            new("Sugar", "KG", null, true));
        using var db = LocalDatabase.Open(path);
        using var cmd = db.CreateCommand();
        void Execute(string sql) { cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
        long Count(string sql) { cmd.CommandText = sql; return Convert.ToInt64(cmd.ExecuteScalar()); }
        Execute("UPDATE InstallationSettings SET SetupComplete=1; UPDATE Businesses SET SetupComplete=1;");
        Execute($"INSERT INTO Parties(Id,BusinessId,Name,Role) VALUES(100,{a},'Supplier','Supplier');");
        string key = Guid.NewGuid().ToString("N");
        IncomingReceipt Buy(string request, string reference = "A-100") =>
            IncomingStockWriter.PostPurchase(path, p, request, [purchase], 200000, 100, reference, 50000, 150000, true);
        var receipt = Buy(key);
        Check(receipt.Number == 1 && Buy(key) == receipt, "Purchase-only invoice posts once without billing");
        Check(Count("SELECT COUNT(*) FROM StockBalances;") == 0 &&
            Count("SELECT SUM(AppliedPaise) FROM PaymentAllocations;") == 200000 &&
            Count("SELECT COUNT(*) FROM Payments WHERE Direction='OUT' AND Purpose='Purchase';") == 2,
            "Purchase-only payments post without inventory");
        Reject<InvalidOperationException>(() => Buy(Guid.NewGuid().ToString("N"), "a-100"),
            "Duplicate supplier reference blocked");
        Reject<InvalidOperationException>(() => IncomingStockWriter.PostPurchase(path, w, Guid.NewGuid().ToString("N"),
            [opening], 200000, null, null, 200000, 0, false), "Inventory-only cannot post purchase");
        string openingKey = Guid.NewGuid().ToString("N");
        var opened = IncomingStockWriter.PostOpening(path, w, openingKey, [opening]);
        Check(opened == IncomingStockWriter.PostOpening(path, w, openingKey, [opening]) &&
            Count($"SELECT BaseTicks FROM StockBalances WHERE BusinessId={b};") == 50000 &&
            Count($"SELECT ValuePaise FROM StockBalances WHERE BusinessId={b};") == 200000 &&
            Count($"SELECT COUNT(*) FROM Payments WHERE BusinessId={b};") == 0, "Standalone opening has no purchase or payment");
        Reject<InvalidOperationException>(() => IncomingStockWriter.PostOpening(path, w, Guid.NewGuid().ToString("N"),
            [opening]), "Second opening denied");
        string combinedKey = Guid.NewGuid().ToString("N");
        Execute("""
            CREATE TRIGGER TestRejectPurchaseAudit BEFORE INSERT ON AuditEvents
            WHEN NEW.Action='PostPurchase' BEGIN SELECT RAISE(ABORT,'Synthetic audit failure'); END;
            """);
        IncomingReceipt Receive() => IncomingStockWriter.PostPurchase(path, k, combinedKey, [combined],
            200000, null, null, 200000, 0, false);
        Reject<SqliteException>(() => Receive(), "Late purchase failure rolls back");
        Check(Count($"SELECT COUNT(*) FROM StockBalances WHERE BusinessId={c};") == 0 &&
            Count($"SELECT COUNT(*) FROM Documents WHERE BusinessId={c};") == 0 &&
            Count($"SELECT COUNT(*) FROM Payments WHERE BusinessId={c};") == 0, "Purchase rollback includes stock and payment");
        Execute("DROP TRIGGER TestRejectPurchaseAudit;");
        var received = Receive();
        Check(received == Receive() && Count($"SELECT BaseTicks FROM StockBalances WHERE BusinessId={c};") == 50000,
            "Purchase and inventory combine atomically without billing");
        IncomingStockWriter.PostPurchase(path, k, Guid.NewGuid().ToString("N"),
            [combined with { UnitCostPaise = 250000 }], 250000, null, null, 250000, 0, false);
        Check(Count($"SELECT BaseTicks FROM StockBalances WHERE BusinessId={c};") == 100000 &&
            Count($"SELECT ValuePaise FROM StockBalances WHERE BusinessId={c};") == 450000,
            "Incoming costs accumulate weighted valuation");
        bool valid = true;
        using var live = OwnerAccess.SignIn(path, "owner", pw, () => valid);
        var current = live.ListBusinesses().Single(x => x.BusinessId == a);
        Check(live.ReadPurchaseProduct(current, purchase.ProductId).Id == purchase.ProductId &&
            live.SearchPurchaseSuppliers(current, "Supplier").Single().Id == 100,
            "Licensed purchase-only catalogue and supplier access");
        valid = false;
        Reject<UnauthorizedAccessException>(() => live.PostOperationalPurchase(current, [purchase], 200000,
            100, "A-101", 200000, 0, false, false), "Unlicensed purchase rejected");
        valid = true;
        var pending = live.PostOperationalPurchase(current, [purchase], 200000, 100, "A-101", 200000, 0, false, false);
        Check(pending.Receipt is { Number: 2 } && live.ResolvePendingPurchase(current) == pending,
            "Licensed purchase committed and recoverable");
        Reject<InvalidOperationException>(() => live.PostOperationalPurchase(current, [purchase], 200000,
            100, "A-102", 200000, 0, false, false), "Pending purchase blocks duplicate posting");
        live.AcknowledgePendingPurchase(current, pending);
        var last = live.ReadPurchaseItemInfo(current, purchase.ProductId, purchase.UnitId);
        Check(last.LastRatePaise == 200000 && last.LastSupplier == "Supplier" && last.Stock is null,
            "Purchase-only last exact unit rate without stock");
        var combinedScope = live.ListBusinesses().Single(x => x.BusinessId == c);
        var latestCombined = live.ReadPurchaseItemInfo(combinedScope, combined.ProductId, combined.UnitId);
        Check(latestCombined.LastRatePaise == 250000 && latestCombined.Stock == 100m && latestCombined.BaseUnit == "KG",
            "Latest selected unit purchase rate and scoped base stock");
        var baseId = live.ReadPurchaseProduct(combinedScope, combined.ProductId).Units.Single(u => u.IsBase).Id;
        Check(live.ReadPurchaseItemInfo(combinedScope, combined.ProductId, baseId).LastRatePaise is null,
            "Alternate packaging rate is not reused for base unit");
        Check(live.ResolvePendingPurchase(current) is null && live.ReadPurchaseHistory(current).Count == 2 &&
            Count($"SELECT COUNT(*) FROM StockBalances WHERE BusinessId={a};") == 0,
            "Purchase-only history and no stock movement");
        var warehouse = live.ListBusinesses().Single(x => x.BusinessId == b);
        var inventory = live.ReadInventory(warehouse, "");
        var sugar = inventory.Single(x => x.Id == newStockId);
        Check(sugar.EpochCount == 0 && sugar.Ticks is null &&
            inventory.Single(x => x.Id == opening.ProductId).Ticks == 50000, "Inventory-only stock list");
        Reject<InvalidOperationException>(() => live.ReadInventory(current, ""), "Inventory OFF denied");
        valid = false;
        Reject<UnauthorizedAccessException>(() => live.PostOpening(warehouse,
            new(sugar.Id, sugar.Revision, sugar.UnitId, sugar.Scale * 2L, 4000)), "Unlicensed opening denied");
        valid = true;
        var newOpening = live.PostOpening(warehouse, new(sugar.Id, sugar.Revision, sugar.UnitId, sugar.Scale * 2L, 4000));
        Check(newOpening.Receipt is not null && live.ResolveOpening(warehouse) == newOpening,
            "Opening stock recovery");
        Reject<InvalidOperationException>(() => live.PostOpening(warehouse,
            new(sugar.Id, sugar.Revision, sugar.UnitId, sugar.Scale * 2L, 4000)), "Pending opening blocks repeat");
        live.AcknowledgeOpening(warehouse, newOpening);
        var savedStock = live.ReadInventory(warehouse, "Sugar").Single();
        Check(savedStock.Ticks == sugar.Scale * 2L && savedStock.ValuePaise == 8000 &&
            live.ReadInventoryMovements(warehouse, sugar.Id).Single().Change == 2m &&
            Count($"SELECT COUNT(*) FROM Payments WHERE BusinessId={b};") == 0,
            "Standalone opening posts stock and movement without payments");
        var loss = live.PostAdjustment(warehouse, savedStock, sugar.Scale, "Physical count shortage", null);
        Check(loss.Receipt is not null && live.ResolveAdjustment(warehouse) == loss, "Adjustment committed and recoverable");
        Reject<InvalidOperationException>(() => live.PostAdjustment(warehouse, savedStock, 0, "Repeated count", null),
            "Pending adjustment blocks repeat");
        live.AcknowledgeAdjustment(warehouse, loss);
        var remaining = live.ReadInventory(warehouse, "Sugar").Single();
        Check(remaining.Ticks == sugar.Scale && remaining.ValuePaise == 4000, "Shortage reduces weighted stock value");
        Reject<InvalidOperationException>(() => live.PostAdjustment(warehouse, savedStock, 0, "Stale physical count", null),
            "Stale count denied");
        var gain = live.PostAdjustment(warehouse, remaining, sugar.Scale * 3L, "Physical count surplus", null);
        live.AcknowledgeAdjustment(warehouse, gain);
        var increased = live.ReadInventory(warehouse, "Sugar").Single();
        var movements = live.ReadInventoryMovements(warehouse, sugar.Id);
        Check(increased.Ticks == sugar.Scale * 3L && increased.ValuePaise == 12000 &&
            movements[0].Change == 2m && movements[0].Kind == "Adjustment" && movements[0].Reason == "Physical count surplus" &&
            movements[1].Change == -1m && Count($"SELECT COUNT(*) FROM Payments WHERE BusinessId={b};") == 0,
            "Surplus uses existing average; movement and reason retained without payments");
        Reject<ArgumentException>(() => live.PostAdjustment(warehouse, increased, increased.Ticks!.Value, "No difference", null),
            "Matching count needs no adjustment");
        cmd.CommandText = "PRAGMA foreign_key_check;";
        Check(cmd.ExecuteScalar() is null, "Incoming documents foreign keys");
    }

    private static void IndependentModuleTests(string folder)
    {
        string path = Path.Combine(folder, "independent-modules.db");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long purchase = DeveloperSetup.StageBusiness(path, "developer", dev, "Purchase", "Retail",
            ShopProfile.PurchaseOnly, "owner", "Owner", pw);
        long inventory = DeveloperSetup.StageBusiness(path, "developer", dev, "Stock", "Retail",
            ShopProfile.InventoryOnly, "owner", "", pw, true);
        long billing = DeveloperSetup.StageBusiness(path, "developer", dev, "Billing", "Retail",
            ShopProfile.BillingOnly, "owner", "", pw, true);
        using var session = OwnerAccess.SignIn(path, "owner", pw);
        var scopes = session.ListBusinesses();
        var p = scopes.Single(x => x.BusinessId == purchase);
        var i = scopes.Single(x => x.BusinessId == inventory);
        var b = scopes.Single(x => x.BusinessId == billing);
        Check(p.Modules == (ShopModules.Purchase | ShopModules.Supplier) &&
            i.Modules == ShopModules.Inventory && b.Modules.HasFlag(ShopModules.Billing),
            "Independent purchase, inventory and billing presets");
        long item = session.CreateStagedProduct(purchase, p.LocationId, p.SettingsRevision,
            new("Rice", "KG", 6000, Barcode: "RICE"));
        Check(session.SearchStagedProducts(purchase, p.LocationId).Count == 1,
            "Purchase-only catalogue remains available");
        Reject<InvalidOperationException>(() => session.ReadPosPreviewProduct(purchase, p.LocationId, item),
            "Purchase-only business cannot open POS product preview");
        Reject<InvalidOperationException>(() => session.ScanPosPreview(purchase, p.LocationId, "RICE"),
            "Purchase-only business cannot scan into POS");
        Reject<ArgumentException>(() => DeveloperSetup.SaveStagedModules(path, "developer", dev,
            purchase, p.SettingsRevision, ShopModules.Purchase | ShopModules.SalesReturn, "owner", pw),
            "Sales return requires billing");
        DeveloperSetup.SaveStagedModules(path, "developer", dev, billing, b.SettingsRevision,
            ShopModules.Inventory, "owner", pw);
        Check(!session.ListBusinesses().Single(x => x.BusinessId == billing).Modules.HasFlag(ShopModules.Billing),
            "Billing can be disabled in unused staged business");
        Check(session.ListBusinesses().Single(x => x.BusinessId == purchase).Modules == p.Modules,
            "Other business configuration unchanged");
    }

    private static void InventorySaleTests(string folder)
    {
        string path = Path.Combine(folder, "inventory-sale.db");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long a = DeveloperSetup.StageBusiness(path, "developer", dev, "A", "Retail",
            ShopProfile.BillingInventory, "owner", "Owner", pw);
        using var session = OwnerAccess.SignIn(path, "owner", pw);
        var x = session.ListBusinesses().Single();
        long rice = session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision,
            new("Rice", "KG", 6000, true, AlternateUnits: [new("BAG", 50)]));
        long service = session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new("Service", "PCS", 1000));
        long unknown = session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new("Unknown cost", "PCS", 100, true));
        var product = session.ReadPosPreviewProduct(a, x.LocationId, rice);
        var cart = new PosPreviewCart();
        cart.Add(product.Select(product.Units.Single(u => !u.IsBase).Id), 1);
        cart.Add(product.Select(product.Units.Single(u => u.IsBase).Id), 2250);
        var untracked = session.ReadPosPreviewProduct(a, x.LocationId, service);
        cart.Add(untracked.Select(untracked.Units.Single().Id), 1);
        var unknownCost = session.ReadPosPreviewProduct(a, x.LocationId, unknown);
        cart.Add(unknownCost.Select(unknownCost.Units.Single().Id), 1);
        using var db = LocalDatabase.Open(path);
        using var cmd = db.CreateCommand();
        void Execute(string sql) { cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
        long Count(string sql) { cmd.CommandText = sql; return Convert.ToInt64(cmd.ExecuteScalar()); }
        Execute("UPDATE InstallationSettings SET SetupComplete=1; UPDATE Businesses SET SetupComplete=1;");
        Execute($"INSERT INTO StockBalances(BusinessId,LocationId,BusinessProductId,Epoch,BaseTicks,ValuePaise) VALUES({a},{x.LocationId},{rice},1,50000,200000),({a},{x.LocationId},{unknown},1,1,NULL);");
        string key = Guid.NewGuid().ToString("N");
        SaleReceipt Post(string request) => SaleWriter.Post(path, x, request, cart.Lines,
            314600, 314600, 0, 314600, false);
        Reject<InvalidOperationException>(() => Post(key), "Mixed-unit aggregate oversell blocked");
        Check(Count("SELECT COUNT(*) FROM Documents;") == 0, "Oversell creates no invoice");
        Execute($"UPDATE StockBalances SET BaseTicks=60000,ValuePaise=240000 WHERE BusinessProductId={rice};");
        Execute("""
            CREATE TRIGGER TestRejectStockMovement BEFORE INSERT ON StockMovements
            WHEN NEW.Leg='Sale' BEGIN SELECT RAISE(ABORT,'Synthetic movement failure'); END;
            """);
        Reject<SqliteException>(() => Post(key), "Stock ledger failure rolls back sale");
        Check(Count($"SELECT BaseTicks FROM StockBalances WHERE BusinessProductId={rice};") == 60000 &&
            Count("SELECT COUNT(*) FROM Documents;") == 0 && Count("SELECT COUNT(*) FROM Payments;") == 0 &&
            Count("SELECT MIN(NextNumber) FROM NumberSequences;") == 1, "Stock and financial rollback");
        Execute("DROP TRIGGER TestRejectStockMovement;");
        var receipt = Post(key);
        Check(receipt.Number == 1 && Post(key) == receipt, "Tracked invoice retry returns original");
        Check(Count($"SELECT BaseTicks FROM StockBalances WHERE BusinessProductId={rice};") == 7750 &&
            Count($"SELECT ValuePaise FROM StockBalances WHERE BusinessProductId={rice};") == 31000 &&
            Count("SELECT SUM(CostPaise) FROM DocumentLines;") == 209000 &&
            Count("SELECT SUM(DeltaValuePaise) FROM StockMovements;") == -209000,
            "Mixed-unit deduction and weighted valuation reconcile");
        Check(Count("SELECT COUNT(*) FROM StockMovements;") == 3 &&
            Count($"SELECT COUNT(*) FROM StockMovements WHERE BusinessProductId={service};") == 0 &&
            Count($"SELECT COUNT(*) FROM DocumentLines WHERE BusinessProductId={unknown} AND CostPaise IS NULL;") == 1 &&
            Count($"SELECT ValuePaise FROM StockBalances WHERE BusinessProductId={unknown};") == 0,
            "Untracked item excluded; unknown cost retained and zero balance cleared");
        Reject<InvalidOperationException>(() => Post(Guid.NewGuid().ToString("N")), "Repeated distinct sale cannot oversell");
        Check(new SaleStockBalance(1, 1, 3, 100, 0).AllocateCost(1) == 33 &&
            new SaleStockBalance(1, 1, 1, 34, 0).AllocateCost(1) == 34, "Last unit consumes exact residual value");
        cmd.CommandText = "PRAGMA foreign_key_check;";
        Check(cmd.ExecuteScalar() is null, "Tracked sale foreign keys");
    }

    private static void LicensedCheckoutTests(string folder)
    {
        string path = Path.Combine(folder, "licensed-checkout.db");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long a = DeveloperSetup.StageBusiness(path, "developer", dev, "Counter", "Retail",
            ShopProfile.BillingCredit, "owner", "Owner", pw);
        long b = DeveloperSetup.StageBusiness(path, "developer", dev, "Other", "Retail",
            ShopProfile.BillingOnly, "other", "Other", pw);
        bool valid = true; // Internal test double only; the WPF host uses real signed licence verification.
        using var session = OwnerAccess.SignIn(path, "owner", pw, () => valid);
        var staged = session.ListBusinesses().Single();
        long customerId = session.CreateStagedParty(a, staged.LocationId, staged.SettingsRevision,
            new("Credit customer", PartyTradingRole.Customer, "5550100"));
        var customer = session.SearchCheckoutCustomers(a, staged.LocationId, "Credit").Single();
        Check(customer.Id == customerId, "Checkout search returns active customer");
        session.SetStagedCreditLimit(a, staged.LocationId, staged.SettingsRevision,
            customerId, customer.Revision, 3000, "Approved checkout credit");
        long item = session.CreateStagedProduct(a, staged.LocationId, staged.SettingsRevision, new("Tea", "CUP", 1000));
        var product = session.ReadPosPreviewProduct(a, staged.LocationId, item);
        var cart = new PosPreviewCart();
        cart.Add(product.Select(product.Units.Single().Id), 2);
        Reject<InvalidOperationException>(() => session.PostOperationalSale(staged, cart.Lines,
            2000, 2000, 0, 2000, false), "Staging cannot post");
        using var db = LocalDatabase.Open(path);
        using var cmd = db.CreateCommand();
        void Execute(string sql) { cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
        long Count(string sql) { cmd.CommandText = sql; return Convert.ToInt64(cmd.ExecuteScalar()); }
        Execute("UPDATE InstallationSettings SET SetupComplete=1; UPDATE Businesses SET SetupComplete=1;");
        var scope = session.ListBusinesses().Single();
        using var previewOnly = OwnerAccess.SignIn(path, "owner", pw);
        Reject<UnauthorizedAccessException>(() => previewOnly.PostOperationalSale(scope, cart.Lines,
            2000, 2000, 0, 2000, false), "Public preview has no posting authority");
        valid = false;
        Reject<UnauthorizedAccessException>(() => session.PostOperationalSale(scope, cart.Lines,
            2000, 2000, 0, 2000, false), "Invalid licence prevents posting");
        Check(Count("SELECT COUNT(*) FROM Documents;") == 0, "Denied checkout writes no invoice");
        valid = true;
        Check(session.SearchStagedProducts(a, scope.LocationId).Count == 1, "Licensed operational catalogue read");
        Reject<UnauthorizedAccessException>(() => previewOnly.CreateStagedProduct(a, scope.LocationId, scope.SettingsRevision,
            new("Preview write", "PCS", 100)), "Public preview cannot write completed catalogue");
        valid = false;
        Reject<UnauthorizedAccessException>(() => session.CreateStagedProduct(a, scope.LocationId, scope.SettingsRevision,
            new("Expired licence write", "PCS", 100)), "Invalid licence prevents operational catalogue writes");
        valid = true;
        using var other = OwnerAccess.SignIn(path, "other", pw, () => true);
        Reject<UnauthorizedAccessException>(() => other.ResolvePendingSale(scope), "Other owner cannot recover checkout");
        Execute("""
            CREATE TRIGGER TestCheckoutFailure BEFORE INSERT ON AuditEvents
            WHEN NEW.Action='PostSale' BEGIN SELECT RAISE(ABORT,'Synthetic checkout failure'); END;
            """);
        // Keep this injected trigger on V9: the canonical migration must reject
        // unexpected DDL, so test the late posting failure with exact UPI instead.
        Reject<SqliteException>(() => session.PostOperationalSale(scope, cart.Lines, 2000, 0, 2000, 0, true),
            "Late failure retains pending request");
        var failed = session.ResolvePendingSale(scope) ?? throw new InvalidOperationException("Missing pending marker");
        Check(failed.Receipt is null && Count("SELECT COUNT(*) FROM Documents;") == 0,
            "Failed checkout resolves to no committed invoice");
        Check(session.PostOperationalSale(scope, cart.Lines, 2000, 2000, 0, 2000, false) == failed,
            "Unacknowledged outcome blocks new posting");
        session.AcknowledgePendingSale(scope, failed);
        Execute("DROP TRIGGER TestCheckoutFailure;");
        var saved = session.PostOperationalSale(scope, cart.Lines, 2000, 2000, 0, 2000, false);
        Check(saved.Receipt is { Number: 1, TotalPaise: 2000 } &&
            Count("PRAGMA user_version;") == 10, "Actual invoice posted with atomic V10 upgrade");
        using var restarted = OwnerAccess.SignIn(path, "owner", pw, () => valid);
        var refreshed = restarted.ListBusinesses().Single();
        Check(restarted.ResolvePendingSale(refreshed) == saved, "Restart recovers committed invoice by durable key");
        Check(restarted.PostOperationalSale(refreshed, cart.Lines, 2000, 2000, 0, 2000, false) == saved &&
            Count("SELECT COUNT(*) FROM Documents;") == 1 && Count("SELECT COUNT(*) FROM Payments;") == 1,
            "Pending success never produces duplicate invoice or payment");
        Reject<InvalidOperationException>(() => restarted.PostOperationalSale(refreshed, cart.Lines,
            2000, 2000, 0, 2000, false, rejectPending: true),
            "Fresh checkout cannot mistake recovered invoice for a newly posted sale");
        Check(Count("SELECT COUNT(*) FROM Documents;") == 1, "Fresh-only rejection leaves committed invoice unchanged");
        restarted.AcknowledgePendingSale(refreshed, saved);
        Check(restarted.ResolvePendingSale(refreshed) is null, "Acknowledged request cleared");
        var second = restarted.PostOperationalSale(refreshed, cart.Lines, 2000, 0, 2000, 0, true);
        Check(second.Receipt is { Number: 2 } && Count("SELECT COUNT(*) FROM Documents;") == 2,
            "Next explicit sale posts independently");
        valid = false;
        Reject<UnauthorizedAccessException>(() => restarted.AcknowledgePendingSale(refreshed, second),
            "Expired licence cannot silently clear pending outcome");
        valid = true;
        restarted.AcknowledgePendingSale(refreshed, second);
        var due = BusinessDate.FromUtc(DateTime.UtcNow, "India Standard Time").AddDays(30);
        var quoted = restarted.ValidatePosPreviewCheckout(a, refreshed.LocationId, refreshed.SettingsRevision,
            cart.Lines, 2000, 500, 500, 500, true, customerId, due);
        Check(quoted.OutstandingPaise == 1000, "Mixed checkout quote");
        var credit = restarted.PostOperationalSale(refreshed, cart.Lines, 2000, 500, 500, 500, true, customerId, due);
        Check(credit.Receipt is { Number: 3 } && restarted.ResolvePendingSale(refreshed) == credit &&
            PartyLedgerService.Read(path, refreshed, customerId).ReceivablePaise == 1000, "Licensed credit posts once");
        restarted.AcknowledgePendingSale(refreshed, credit);
        var receipt = restarted.ReadPostedInvoice(refreshed, credit.Receipt!.Id);
        Check(receipt.Cash == 500 && receipt.Upi == 500 && receipt.Outstanding == 1000 &&
            receipt.Total == 2000 && receipt.Lines.Single().Quantity == 2 && receipt.Customer == "Credit customer",
            "Invoice uses original posted amounts and exact unit quantities");
        PartyLedgerService.Pay(path, refreshed, customerId, credit.Receipt.Id, Guid.NewGuid().ToString("N"),
            400, 1000, "Cash", false);
        var reprint = restarted.ReadPostedInvoice(refreshed, credit.Receipt.Id);
        Check(reprint.Outstanding == 1000 && reprint.Cash == 500 &&
            PartyLedgerService.Read(path, refreshed, customerId).ReceivablePaise == 600,
            "Later collections do not alter original invoice");
        Check(restarted.ReadPrinter(refreshed) is null && restarted.SavePrinter(refreshed, "Synthetic printer") &&
            restarted.ReadPrinter(refreshed) == "Synthetic printer", "Location printer preference persists");
        Reject<UnauthorizedAccessException>(() => other.SavePrinter(refreshed, "Other printer"), "Cross-business printer update denied");
        Check(restarted.ReadInvoiceHistory(refreshed).Count == 3 &&
            restarted.ReadInvoiceHistory(refreshed, credit.Receipt.Id).Count == 2, "Invoice history cursor");
        Reject<UnauthorizedAccessException>(() => other.ReadPostedInvoice(refreshed, credit.Receipt.Id),
            "Cross-business receipt denied");
        Reject<ArgumentException>(() => restarted.PostOperationalSale(refreshed, cart.Lines,
            2000, 0, 0, 0, false, customerId, due.AddDays(-365)), "Invalid due date rejected");
        long liveItem = restarted.CreateStagedProduct(a, refreshed.LocationId, refreshed.SettingsRevision,
            new("Live product", "PCS", 500, AlternateUnits: [new("BOX", 12)]));
        Check(restarted.SearchStagedProducts(a, refreshed.LocationId, "Live product").Single().Id == liveItem,
            "Licensed owner can create products after posted transactions");
        var pack = restarted.ReadStagedProductUnits(a, refreshed.LocationId, liveItem).Single(u => !u.IsBase);
        Check(restarted.ChangeStagedProductUnits(a, refreshed.LocationId, refreshed.SettingsRevision,
            liveItem, 0, [new("BOX", 24)], pack.Id) == 1, "Live unit replacement preserves immutable identity");
        var replacement = restarted.ReadStagedProductUnits(a, refreshed.LocationId, liveItem).Single(u => !u.IsBase);
        Check(replacement.Id != pack.Id && replacement.Numerator == 24 &&
            Count($"SELECT COUNT(*) FROM ProductUnits WHERE Id={pack.Id} AND Active=0 AND Numerator=12;") == 1,
            "Retired conversion remains unchanged");
        Check(restarted.UpdateStagedUnitPrice(a, refreshed.LocationId, refreshed.SettingsRevision,
            liveItem, 1, replacement.Id, 10000) == 2, "Live alternate price update");
        Check(restarted.AddStagedUnitBarcode(a, refreshed.LocationId, refreshed.SettingsRevision,
            liveItem, 2, replacement.Id, "LIVE-BOX") == 3, "Live barcode attachment");
        Check(restarted.ResolveStagedBarcode(a, refreshed.LocationId, "LIVE-BOX")?.Unit.Id == replacement.Id,
            "Live barcode resolves correct unit");
        Reject<InvalidOperationException>(() => restarted.RemoveStagedUnitBarcode(a, refreshed.LocationId,
            refreshed.SettingsRevision, liveItem, 3, replacement.Id, "LIVE-BOX"),
            "Barcode removal remains setup-only pending history review");
        Check(restarted.UpdateStagedPrice(a, refreshed.LocationId, refreshed.SettingsRevision,
            item, product.Revision, 1500) == product.Revision + 1, "Live selling price update after invoices");
        Reject<ArgumentException>(() => restarted.ValidatePosPreviewCheckout(a, refreshed.LocationId, refreshed.SettingsRevision,
            cart.Lines, 2000, 2000, 0, 2000, false), "Old cart rejected after live price change");
        var originalInvoice = restarted.ReadPostedInvoice(refreshed, credit.Receipt.Id);
        Check(originalInvoice.Total == 2000 && originalInvoice.Lines.Single().RatePaise == receipt.Lines.Single().RatePaise &&
            Count("SELECT COUNT(*) FROM Documents;") == 3, "Live catalogue edits preserve posted invoice values");
        long fractional = restarted.CreateStagedProduct(a, refreshed.LocationId, refreshed.SettingsRevision,
            new("Rounded item", "PCS", 3320));
        var roundedProduct = restarted.ReadPosPreviewProduct(a, refreshed.LocationId, fractional);
        var roundedCart = new PosPreviewCart();
        roundedCart.Add(roundedProduct.Select(roundedProduct.Units.Single().Id), 1);
        Reject<ArgumentException>(() => restarted.PostOperationalSale(refreshed, roundedCart.Lines, 3320, 3320, 0, 5000, false),
            "Operational full cash cannot bypass rounding");
        var roundedSale = restarted.PostOperationalSale(refreshed, roundedCart.Lines, 3320, 3300, 0, 5000, false);
        Check(roundedSale.Receipt is { TotalPaise: 3300 } &&
            restarted.ResolvePendingSale(refreshed) == roundedSale, "Operational rounded posting and pending recovery");
        var roundedInvoice = restarted.ReadPostedInvoice(refreshed, roundedSale.Receipt!.Id);
        Check(roundedInvoice.Total == 3300 && roundedInvoice.RoundOffPaise == -20 &&
            roundedInvoice.Lines.Single().TotalPaise == 3320 && roundedInvoice.Outstanding == 0 &&
            roundedInvoice.Change == 1700, "Rounded original receipt snapshot");
        restarted.AcknowledgePendingSale(refreshed, roundedSale);
        Execute($"UPDATE BusinessUsers SET Active=0 WHERE BusinessId={a};");
        Reject<UnauthorizedAccessException>(() => restarted.ResolvePendingSale(refreshed), "Revoked owner cannot recover or post");
        Check(b != a, "Independent business fixture");
    }

    private static void BillingOnlyPostingTests(string folder)
    {
        var beforeMidnight = new DateTime(2026, 12, 6, 18, 29, 59, DateTimeKind.Utc);
        var midnight = beforeMidnight.AddSeconds(1);
        foreach (string zone in new[] { "India Standard Time", "Asia/Kolkata", "Asia/Calcutta" })
        {
            Check(BusinessDate.FromUtc(beforeMidnight, zone) == new DateOnly(2026, 12, 6) &&
                BusinessDate.FromUtc(midnight, zone) == new DateOnly(2026, 12, 7),
                "Indian business midnight: " + zone);
        }
        Reject<TimeZoneNotFoundException>(() => BusinessDate.FromUtc(midnight, "Invalid/Unknown"),
            "Unknown timezone fails closed");
        Reject<ArgumentException>(() => BusinessDate.FromUtc(DateTime.SpecifyKind(midnight, DateTimeKind.Unspecified),
            "India Standard Time"), "Ambiguous timestamp rejected");
        string path = Path.Combine(folder, "billing-post.db");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long a = DeveloperSetup.StageBusiness(path, "developer", dev, "A", "Retail",
            ShopProfile.BillingOnly, "owner", "Owner", pw);
        long b = DeveloperSetup.StageBusiness(path, "developer", dev, "B", "Retail",
            ShopProfile.FullRetail, "owner", "", pw, true);
        using var session = OwnerAccess.SignIn(path, "owner", pw);
        var x = session.ListBusinesses().Single(s => s.BusinessId == a);
        var y = session.ListBusinesses().Single(s => s.BusinessId == b);
        long rice = session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision,
            new("Rice", "KG", 6000, AlternateUnits: [new("BAG", 50)]));
        var product = session.ReadPosPreviewProduct(a, x.LocationId, rice);
        var cart = new PosPreviewCart();
        cart.Add(product.Select(product.Units.Single(u => !u.IsBase).Id), 1);
        cart.Add(product.Select(product.Units.Single(u => u.IsBase).Id), 2250);
        string key = Guid.NewGuid().ToString("N");
        SaleReceipt Post(string request, long cash = 100000, long upi = 213500)
            => SaleWriter.Post(path, x, request, cart.Lines, 313500, cash, upi, cash + 20000, true);
        Reject<InvalidOperationException>(() => Post(key), "Unfinished setup cannot post");
        using var db = LocalDatabase.Open(path);
        using var cmd = db.CreateCommand();
        void Execute(string sql) { cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
        long Count(string sql) { cmd.CommandText = sql; return Convert.ToInt64(cmd.ExecuteScalar()); }
        // Synthetic completed fixture only; this is not an installer or licence activation API.
        Execute("UPDATE InstallationSettings SET SetupComplete=1; UPDATE Businesses SET SetupComplete=1;");
        Reject<InvalidOperationException>(() => SaleWriter.Post(path, y, key, cart.Lines,
            313500, 100000, 213500, 120000, true), "Inventory/register mode rejected without posting support");
        Execute("""
            CREATE TRIGGER TestRejectSaleAudit BEFORE INSERT ON AuditEvents
            WHEN NEW.Action='PostSale' BEGIN SELECT RAISE(ABORT,'Synthetic posting failure'); END;
            """);
        Reject<SqliteException>(() => Post(key), "Late audit failure rolls back entire checkout");
        Check(Count("SELECT COUNT(*) FROM Documents;") == 0 &&
            Count("SELECT COUNT(*) FROM DocumentLines;") == 0 &&
            Count("SELECT COUNT(*) FROM Payments;") == 0 &&
            Count("SELECT COUNT(*) FROM PaymentAllocations;") == 0 &&
            Count("SELECT MIN(NextNumber) FROM NumberSequences;") == 1, "All financial and sequence writes rolled back");
        Execute("DROP TRIGGER TestRejectSaleAudit;");
        var receipt = Post(key);
        Check(receipt.Number == 1 && receipt.TotalPaise == 313500, "First mixed-unit invoice committed");
        Check(Post(key) == receipt, "Same request returns same committed invoice");
        Reject<InvalidOperationException>(() => Post(key, 110000, 203500), "Same key with different allocation rejected");
        Check(Count("SELECT COUNT(*) FROM Documents WHERE State='Posted';") == 1 &&
            Count("SELECT COUNT(*) FROM DocumentLines;") == 2 &&
            Count("SELECT SUM(BaseQuantityTicks) FROM DocumentLines;") == 52250 &&
            Count("SELECT SUM(NetPaise) FROM DocumentLines;") == 313500,
            "Invoice and immutable mixed-unit lines reconcile");
        Check(Count("SELECT COUNT(*) FROM Payments;") == 2 &&
            Count("SELECT SUM(AppliedPaise) FROM PaymentAllocations;") == 313500 &&
            Count("SELECT ChangePaise FROM Payments WHERE Method='Cash';") == 20000 &&
            Count("SELECT COUNT(*) FROM StockMovements;") == 0 &&
            Count("SELECT COUNT(*) FROM CashRegisterMovements;") == 0,
            "Cash/UPI allocations reconcile without stock or drawer writes");
        Check(Post(Guid.NewGuid().ToString("N")).Number == 2, "Next invoice has independent request and number");
        Check(Count("SELECT COUNT(*) FROM AuditEvents WHERE Action='PostSale';") == 2, "Only successful unique sales audited");
        cmd.CommandText = "PRAGMA foreign_key_check;";
        Check(cmd.ExecuteScalar() is null, "Posted transaction foreign keys");
        // Use the real writer on an isolated migrated copy. No application startup
        // or operational session is permitted to open this candidate yet.
        using var candidate = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(folder, "rounded-sale-candidate.db"),
            Pooling = false,
            ForeignKeys = true
        }.ToString());
        candidate.Open();
        db.BackupDatabase(candidate);
        using (var tx = candidate.BeginTransaction(deferred: false))
        {
            RoundOffSchemaMigration.Apply(candidate, tx);
            tx.Commit();
        }
        var rounded = new PosPreviewCart();
        rounded.Add(product.Select(product.Units.Single(u => u.IsBase).Id), 553);
        Check(rounded.TotalPaise == 3318, "Fractional cart raw amount");
        string roundKey = Guid.NewGuid().ToString("N");
        SaleReceipt CandidatePost(long cash, bool applyRound = true, long upi = 0)
        {
            using var tx = candidate.BeginTransaction(deferred: false);
            var result = SaleWriter.PostInTransaction(candidate, tx, x, roundKey, rounded.Lines,
                3318, cash, upi, cash == 0 ? 0 : 5000, upi > 0, roundCash: applyRound);
            tx.Commit();
            return result;
        }
        long ReadCandidate(string sql)
        {
            using var query = candidate.CreateCommand();
            query.CommandText = sql;
            return Convert.ToInt64(query.ExecuteScalar());
        }
        Reject<ArgumentException>(() => CandidatePost(3318), "Raw cash amount cannot bypass rounded payable");
        Reject<ArgumentException>(() => CandidatePost(3300, upi: 18), "Mixed settlement cannot request cash rounding");
        Check(ReadCandidate("SELECT COUNT(*) FROM Documents;") == 2, "Invalid rounded sales leave no documents");
        var roundReceipt = CandidatePost(3300);
        Check(roundReceipt.Number == 3 && roundReceipt.TotalPaise == 3300 &&
            CandidatePost(3300) == roundReceipt, "Rounded sale commits and replays exactly once");
        Reject<InvalidOperationException>(() => CandidatePost(3300, false), "Retry cannot change rounding policy");
        Check(ReadCandidate("SELECT COUNT(*) FROM Documents;") == 3 &&
            ReadCandidate("SELECT COUNT(*) FROM Documents WHERE RoundOffPaise IS NOT NULL;") == 1 &&
            ReadCandidate("SELECT TotalPaise FROM Documents WHERE RoundOffPaise IS NOT NULL;") == 3318 &&
            ReadCandidate("SELECT RoundOffPaise FROM Documents WHERE RoundOffPaise IS NOT NULL;") == -18 &&
            ReadCandidate("SELECT SUM(NetPaise) FROM DocumentLines WHERE DocumentId=(SELECT Id FROM Documents WHERE RoundOffPaise IS NOT NULL);") == 3318 &&
            ReadCandidate("SELECT SUM(AppliedPaise) FROM PaymentAllocations WHERE DocumentId=(SELECT Id FROM Documents WHERE RoundOffPaise IS NOT NULL);") == 3300 &&
            ReadCandidate("SELECT ChangePaise FROM Payments WHERE RequestKey='" + roundKey + ":Cash';") == 1700,
            "Rounded document, merchandise lines, payment allocation and change reconcile");
        using (var enable = candidate.CreateCommand())
        {
            enable.CommandText = "UPDATE Businesses SET SalesReturnEnabled=1 WHERE Id=$b;";
            enable.Parameters.AddWithValue("$b", x.BusinessId);
            enable.ExecuteNonQuery();
        }
        OrderPaymentHistory History()
        {
            using var tx = candidate.BeginTransaction(deferred: true);
            return OwnerPreviewSession.ReadOrderPaymentHistoryCore(candidate, tx, x, roundReceipt.Id);
        }
        long RefundPart(long quantity, long prior, long amount)
        {
            using var tx = candidate.BeginTransaction(deferred: false);
            long id = OwnerPreviewSession.ReturnSaleInTransaction(candidate, tx, x, roundReceipt.Id,
                amount, 0, "Synthetic rounded return", 1, quantityTicks: quantity, expectedReturnedTicks: prior);
            tx.Commit();
            return id;
        }
        var initial = History();
        Check(initial.Total == 3300 && initial.Received == 3300 && initial.RawRemaining == 3318 &&
            initial.Outstanding == 0 && initial.RoundedCash, "Rounded invoice history reconciles");
        Reject<InvalidOperationException>(() => RefundPart(276, 0, 1656), "Wrong unrounded refund rejected");
        RefundPart(276, 0, 1700);
        var partial = History();
        Check(partial.Total == 1600 && partial.Received == 1600 && partial.RawRemaining == 1662 &&
            partial.Outstanding == 0, "Partial refund uses cumulative rounded value");
        Reject<InvalidOperationException>(() => RefundPart(276, 0, 1700), "Stale rounded return rejected");
        RefundPart(277, 276, 1600);
        var complete = History();
        Check(complete.Returned && complete.Total == 0 && complete.Received == 0 && complete.Outstanding == 0 &&
            ReadCandidate("SELECT SUM(AmountPaise) FROM Payments WHERE Purpose='SaleRefund';") == 3300 &&
            ReadCandidate("SELECT SUM(RoundOffPaise) FROM Documents WHERE Type='SaleReturn';") == -18 &&
            ReadCandidate("SELECT SUM(TotalPaise) FROM Documents WHERE Type='SaleReturn';") == 3318,
            "Full rounded return restores exactly original payment and merchandise value");
        // Cash register uses the actual posted payment, not the merchandise total.
        using (var enable = candidate.CreateCommand())
        {
            enable.CommandText = """
                UPDATE Businesses SET CashRegisterEnabled=1 WHERE Id=$b;
                INSERT INTO CashRegisterSessions(BusinessId,LocationId,RegisterCode,State,OpenedUtc,OpenedBy,OpeningPaise)
                VALUES($b,$l,'MAIN','Open','2026-12-06T00:00:00Z',$actor,0);
                """;
            enable.Parameters.AddWithValue("$b", x.BusinessId);
            enable.Parameters.AddWithValue("$l", x.LocationId);
            enable.Parameters.AddWithValue("$actor", x.OwnerId);
            enable.ExecuteNonQuery();
        }
        long drawerSaleId;
        using (var tx = candidate.BeginTransaction(deferred: false))
        {
            drawerSaleId = SaleWriter.PostInTransaction(candidate, tx, x, Guid.NewGuid().ToString("N"),
                rounded.Lines, 3318, 3300, 0, 5000, false, roundCash: true).Id;
            tx.Commit();
        }
        Check(ReadCandidate("SELECT SUM(DeltaPaise) FROM CashRegisterMovements;") == 3300,
            "Cash drawer records rounded cash sale");
        using (var tx = candidate.BeginTransaction(deferred: false))
        {
            OwnerPreviewSession.ReturnSaleInTransaction(candidate, tx, x, drawerSaleId, 3300, 0, "Drawer refund test");
            tx.Commit();
        }
        Check(ReadCandidate("SELECT COUNT(*) FROM CashRegisterMovements;") == 2 &&
            ReadCandidate("SELECT SUM(DeltaPaise) FROM CashRegisterMovements;") == 0,
            "Rounded sale and full refund restore physical drawer balance");
        var reportDay = new SalesReportDay(new DateOnly(2026, 12, 6), 1, 3318, 0, 3300, 0, 0, 0, 0, 0,
            KnownCost: 2500, KnownCostNetSales: 3318, RoundOff: -18);
        Check(reportDay.MerchandiseNetSales == 3318 && reportDay.NetSales == 3300 &&
            reportDay.GrossProfit == 800 && reportDay.NetCollections == 3300,
            "Report distinguishes merchandise, adjustment, cash and profit");
        Check((reportDay with { MissingCostLines = 1 }).GrossProfit is null, "Unknown profit stays unknown");
        Check(Count("SELECT COUNT(*) FROM Documents;") == 2, "Original V9 billing fixture remains unchanged");
    }

    private static void UnitPriceTests(string folder)
    {
        string path = Path.Combine(folder, "unit-price.db");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long a = DeveloperSetup.StageBusiness(path, "developer", dev, "A", "Retail",
            ShopProfile.BillingOnly, "owner", "Owner", pw);
        long b = DeveloperSetup.StageBusiness(path, "developer", dev, "B", "Retail",
            ShopProfile.FullRetail, "owner", "", pw, true);
        using var session = OwnerAccess.SignIn(path, "owner", pw);
        var x = session.ListBusinesses().Single(s => s.BusinessId == a);
        var y = session.ListBusinesses().Single(s => s.BusinessId == b);
        long rice = session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision,
            new("Rice", "KG", 5000, Barcode: "RICE-KG",
                AlternateUnits: [new("BAG", 25), new("BAG", 50), new("G", 1, 1000)]));
        var units = session.ReadStagedProductUnits(a, x.LocationId, rice);
        var bag = units.Single(u => u.UnitCode == "BAG" && u.Numerator == 25);
        var grams = units.Single(u => u.UnitCode == "G");
        var baseUnit = units.Single(u => u.IsBase);
        Check(UnitSellingPrice.CalculateGross(bag, 2, 1000, 5000) == 250000,
            "Automatic price derives from exact base quantity");
        Check(UnitSellingPrice.CalculateGross(grams, 10, 1000, 5050) == 51,
            "Derived fractional pricing rounds once per line");
        Check(UnitSellingPrice.CalculateGross(bag, 1, 1000, null) is null, "Unpriced unit remains unpriced");
        Check(session.UpdateStagedUnitPrice(a, x.LocationId, x.SettingsRevision, rice, 0,
            bag.Id, 120000) == 1, "Pack override saved");
        Check(session.AddStagedUnitBarcode(a, x.LocationId, x.SettingsRevision, rice, 1,
            bag.Id, "RICE-BAG25") == 2, "Pack barcode saved");
        var scan = session.ResolveStagedBarcode(a, x.LocationId, "RICE-BAG25")!;
        Check(scan.Unit.SellingPriceOverridePaise == 120000 && scan.QuoteGross(2) == 240000,
            "Barcode quote uses pack override");
        Check(session.UpdateStagedUnitPrice(a, x.LocationId, x.SettingsRevision, rice, 2,
            baseUnit.Id, 6000) == 3, "Base edit uses authoritative listing price");
        Check(session.ResolveStagedBarcode(a, x.LocationId, "RICE-KG")!.QuoteGross(1000) == 6000 &&
            session.ResolveStagedBarcode(a, x.LocationId, "RICE-BAG25")!.QuoteGross(1) == 120000,
            "Explicit override unaffected by base price change");
        Reject<ArgumentOutOfRangeException>(() => session.UpdateStagedUnitPrice(a, x.LocationId,
            x.SettingsRevision, rice, 3, bag.Id, 0), "Zero price rejected");
        Reject<InvalidOperationException>(() => session.UpdateStagedUnitPrice(a, x.LocationId,
            x.SettingsRevision, rice, 2, bag.Id, 130000), "Stale price edit rejected");
        Reject<InvalidOperationException>(() => session.UpdateStagedUnitPrice(b, y.LocationId,
            y.SettingsRevision, rice, 3, bag.Id, 130000), "Cross-business price edit rejected");
        Check(session.UpdateStagedUnitPrice(a, x.LocationId, x.SettingsRevision, rice, 3,
            bag.Id, null) == 4, "Null restores derived pricing");
        Check(session.ResolveStagedBarcode(a, x.LocationId, "RICE-BAG25")!.QuoteGross(1) == 150000,
            "Derived pricing tracks current base price");
        var pos = session.ReadPosPreviewProduct(a, x.LocationId, rice);
        var cart = new PosPreviewCart();
        cart.Add(pos.Select(bag.Id), 1);
        cart.Add(pos.Select(baseUnit.Id), 2250);
        cart.Add(session.ResolveStagedBarcode(a, x.LocationId, "RICE-BAG25")!, 1);
        Check(cart.Lines.Count == 2 && cart.Lines.Sum(l => l.BaseTicks) == 52250 &&
            cart.TotalPaise == 313500, "Mixed-unit cart merges only identical packaging");
        var settlement = cart.PreviewSettlement(100000, 213500, 120000, true);
        Check(settlement.ChangePaise == 20000, "Mixed payment preview computes cash change");
        Reject<ArgumentException>(() => cart.PreviewSettlement(100000, 213499, 120000, true), "Underpaid checkout preview rejected");
        Reject<InvalidOperationException>(() => cart.Add(scan, 1), "Stale cart product revision rejected");
        var checkedPayment = session.ValidatePosPreviewCheckout(a, x.LocationId, x.SettingsRevision,
            cart.Lines, 313500, 100000, 213500, 120000, true);
        Check(checkedPayment == settlement, "Checkout revalidates authoritative cart in scoped transaction");
        Reject<ArgumentException>(() => session.ValidatePosPreviewCheckout(a, x.LocationId, x.SettingsRevision,
            cart.Lines, 313501, 100000, 213501, 120000, true), "Expected bill total must match");
        Reject<ArgumentException>(() => session.ValidatePosPreviewCheckout(a, x.LocationId, x.SettingsRevision,
            cart.Lines, 313500, 100000, 213500, 120000, false), "UPI confirmation required");
        Reject<InvalidOperationException>(() => session.ValidatePosPreviewCheckout(b, y.LocationId, y.SettingsRevision,
            cart.Lines, 313500, 100000, 213500, 120000, true), "Other business cannot quote this cart");
        Check(session.UpdateStagedPrice(a, x.LocationId, x.SettingsRevision, rice, 4, 6100) == 5,
            "Price change after cart creation");
        Reject<ArgumentException>(() => session.ValidatePosPreviewCheckout(a, x.LocationId, x.SettingsRevision,
            cart.Lines, 313500, 100000, 213500, 120000, true), "Stale price rejected at checkout");
        SettlementParityTests();
        cart.ChangeQuantity(1, 3250);
        Check(cart.TotalPaise == 319500 && cart.Lines[1].BaseTicks == 3250, "Quantity edit recalculates original unit and total");
        Reject<ArgumentException>(() => cart.ChangeQuantity(1, 0), "Zero quantity edit rejected");
        Check(cart.TotalPaise == 319500, "Rejected edit preserves cart");
        cart.ChangeQuantity(1, 2250);
        cart.RemoveAt(0);
        Check(cart.TotalPaise == 13500, "Cart removal recalculates total");
        cart.Clear();
        Check(cart.TotalPaise == 0, "Clear cart");
        using var db = LocalDatabase.Open(path);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM AuditEvents WHERE Action='StageUnitPrice';";
        Check(Convert.ToInt64(cmd.ExecuteScalar()) == 2, "Unit pricing audit counts successful changes only");
        cmd.CommandText = "SELECT COUNT(*) FROM ProductUnits WHERE IsBase=1 AND SellingPricePaise IS NOT NULL;";
        Check(Convert.ToInt64(cmd.ExecuteScalar()) == 0, "No duplicated base price");
        cmd.CommandText = "SELECT COUNT(*) FROM Documents;";
        Check(Convert.ToInt64(cmd.ExecuteScalar()) == 0, "Pricing does not post transactions");
    }

    private static void SettlementParityTests()
    {
        var cash = SaleSettlement.Calculate(100000, 100000, 0, 120000, false, false);
        Check(cash.ChangePaise == 20000 && cash.PaidPaise == 100000, "Cash tender is not paid amount");
        var upi = SaleSettlement.Calculate(100000, 0, 100000, 0, false, true);
        Check(upi.OutstandingPaise == 0 && upi.ChangePaise == 0, "Full UPI allocation");
        var partial = SaleSettlement.Calculate(100000, 30000, 40000, 50000, true, true);
        Check(partial.OutstandingPaise == 30000 && partial.ChangePaise == 20000, "Partial credit allocation arithmetic");
        Check(SaleSettlement.Calculate(100000, 0, 0, 0, true, false).OutstandingPaise == 100000,
            "Unpaid credit allocation arithmetic");
        Check(SaleSettlement.Calculate(0, 0, 0, 0, false, false).PaidPaise == 0, "Zero-value settlement");
        Reject<ArgumentException>(() => SaleSettlement.Calculate(100000, 100000, 1, 100000, false, true), "Overpayment denied");
        Reject<ArgumentException>(() => SaleSettlement.Calculate(100000, 30000, 40000, 30000, false, true), "No implicit credit");
        Reject<ArgumentException>(() => SaleSettlement.Calculate(100000, 30000, 70000, 29999, false, true), "Insufficient cash tender denied");
        Reject<ArgumentException>(() => SaleSettlement.Calculate(100000, 0, 100000, 10, false, true), "UPI cannot create cash change");
        Reject<ArgumentException>(() => SaleSettlement.Calculate(100000, 30000, 70000, 30000, true, true), "Fully paid sale is not credit");
        Reject<ArgumentException>(() => SaleSettlement.Calculate(100000, -1, 100000, 0, false, true), "Negative payment denied");
        Reject<ArgumentException>(() => SaleSettlement.Calculate(100000, 100000, 0, 100000, false, true), "Unexpected UPI confirmation denied");
        var balance = new InvoiceBalance(100000, 40000);
        Check(balance.PaymentStatus == "Partial" && balance.OutstandingPaise == 60000 &&
            balance.CanCollect(40000, 60000) && !balance.CanCollect(40000, 50000) &&
            !balance.CanCollect(60001, 60000) && !balance.CanAdjustUnpaid(60001),
            "Collection and unpaid return use current outstanding");
        Check(new InvoiceBalance(100000, 0).PaymentStatus == "Unpaid" &&
            new InvoiceBalance(80000, 80000).PaymentStatus == "Paid", "Payment status derived from net balances");
        var invalid = new InvoiceBalance(100000, 100001);
        Check(!invalid.IsValid && invalid.PaymentStatus == "Invalid" && !invalid.CanCollect(1, -1) &&
            !invalid.CanAdjustUnpaid(0), "Inconsistent history blocks further settlement");
    }

    private static void UnitBarcodeTests(string folder)
    {
        string path = Path.Combine(folder, "unit-barcode.db");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long a = DeveloperSetup.StageBusiness(path, "developer", dev, "A", "Retail",
            ShopProfile.BillingOnly, "owner", "Owner", pw);
        long b = DeveloperSetup.StageBusiness(path, "developer", dev, "B", "Retail",
            ShopProfile.FullRetail, "owner", "", pw, true);
        using var session = OwnerAccess.SignIn(path, "owner", pw);
        var x = session.ListBusinesses().Single(s => s.BusinessId == a);
        var y = session.ListBusinesses().Single(s => s.BusinessId == b);
        long rice = session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision,
            new("Rice", "KG", 5000, Barcode: "RICE-KG", AlternateUnits: [new("BAG", 25), new("BAG", 50)]));
        var units = session.ReadStagedProductUnits(a, x.LocationId, rice);
        var small = units.Single(u => u.UnitCode == "BAG" && u.Numerator == 25);
        var large = units.Single(u => u.UnitCode == "BAG" && u.Numerator == 50);
        Check(session.AddStagedUnitBarcode(a, x.LocationId, x.SettingsRevision, rice, 0,
            small.Id, "4006381333931") == 1, "Unit barcode attached");
        Check(session.AddStagedUnitBarcode(a, x.LocationId, x.SettingsRevision, rice, 1,
            large.Id, "RICE-BAG50") == 2, "Second pack barcode attached");
        Check(session.ResolveStagedBarcode(a, x.LocationId, "04006381333931")?.Unit == small &&
            session.ResolveStagedBarcode(a, x.LocationId, "rice-bag50")?.Unit == large &&
            session.ResolveStagedBarcode(a, x.LocationId, "RICE-KG")?.Unit.IsBase == true,
            "Exact scan identifies packaging, not only product");
        Check(session.ResolveStagedBarcode(b, y.LocationId, "RICE-BAG50") is null, "Scan scoped by business");
        Reject<SqliteException>(() => session.AddStagedUnitBarcode(a, x.LocationId, x.SettingsRevision,
            rice, 2, large.Id, "04006381333931"), "Equivalent packaging barcode duplicate rolls back");
        Reject<InvalidOperationException>(() => session.AddStagedUnitBarcode(a, x.LocationId, x.SettingsRevision,
            rice, 1, large.Id, "STALE"), "Stale barcode edit rejected");
        Reject<InvalidOperationException>(() => session.ChangeStagedProductUnits(a, x.LocationId, x.SettingsRevision,
            rice, 2, [], small.Id), "Barcode-bound unit retirement rejected");
        long other = session.CreateStagedProduct(b, y.LocationId, y.SettingsRevision,
            new("Other rice", "KG", 7000, true, AlternateUnits: [new("BAG", 20)]));
        long otherPack = session.ReadStagedProductUnits(b, y.LocationId, other).Single(u => !u.IsBase).Id;
        Reject<ArgumentException>(() => session.AddStagedUnitBarcode(a, x.LocationId, x.SettingsRevision,
            rice, 2, otherPack, "OTHER-PACK"), "Foreign unit attachment rejected");
        Check(session.AddStagedUnitBarcode(b, y.LocationId, y.SettingsRevision, other, 0,
            otherPack, "RICE-BAG50") == 1, "Same code allowed in independent business");
        Check(session.ResolveStagedBarcode(b, y.LocationId, "RICE-BAG50")?.Unit.Numerator == 20,
            "Independent business pack factor");
        long sku = session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision,
            new("SKU", "PCS", 100, Sku: "036000291452"));
        Check(sku != rice, "Separate SKU listing");
        Reject<ArgumentException>(() => session.AddStagedUnitBarcode(a, x.LocationId, x.SettingsRevision,
            rice, 2, small.Id, "00036000291452"), "Unit barcode cannot collide with equivalent SKU");
        Check(session.SearchStagedProducts(a, x.LocationId, "Rice").Single().Revision == 2,
            "Failed unit barcode writes leave revision unchanged");
        using var db = LocalDatabase.Open(path);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM AuditEvents WHERE Action='StageUnitBarcode';";
        Check(Convert.ToInt64(cmd.ExecuteScalar()) == 3, "Only committed barcode changes audited");
        Check(session.ReadStagedUnitBarcodes(a, x.LocationId, rice).Count == 3,
            "Read scoped unit barcode assignments");
        Reject<ArgumentException>(() => session.RemoveStagedUnitBarcode(a, x.LocationId, x.SettingsRevision,
            rice, 2, large.Id, "04006381333931"), "Cannot remove another unit's barcode");
        Check(session.RemoveStagedUnitBarcode(a, x.LocationId, x.SettingsRevision,
            rice, 2, small.Id, "4006381333931") == 3, "Staged barcode removal succeeds");
        Check(session.ResolveStagedBarcode(a, x.LocationId, "04006381333931") is null,
            "Removed code no longer resolves");
        Check(session.ChangeStagedProductUnits(a, x.LocationId, x.SettingsRevision,
            rice, 3, [], small.Id) == 4, "Unbound alternate can retire");
        Check(session.ResolveStagedBarcode(a, x.LocationId, "RICE-BAG50")?.Unit.Id == large.Id,
            "Other packaging barcode unaffected");
        cmd.CommandText = "PRAGMA foreign_key_check;";
        Check(cmd.ExecuteScalar() is null, "Unit barcode foreign keys");
    }

    private static void BarcodeTests(string folder)
    {
        string path = Path.Combine(folder, "barcode.db");
        const string dev = "Synthetic-Developer-123", pw = "Synthetic-Owner-456";
        DeveloperSetup.Commission(path, "developer", "Developer", dev);
        long a = DeveloperSetup.StageBusiness(path, "developer", dev, "A", "Retail", ShopProfile.BillingOnly, "owner", "Owner", pw);
        long b = DeveloperSetup.StageBusiness(path, "developer", dev, "B", "Retail", ShopProfile.BillingOnly, "owner", "", pw, true);
        using var session = OwnerAccess.SignIn(path, "owner", pw);
        var x = session.ListBusinesses().Single(s => s.BusinessId == a); var y = session.ListBusinesses().Single(s => s.BusinessId == b);
        const string ean = "4006381333931", canonical = "04006381333931";
        Check(OwnerPreviewSession.NormalizeBarcode(ean) == BarcodeNormalizer.Normalize(ean), "Legacy barcode entry point delegates to independent normalizer");
        Check(BarcodeNormalizer.Normalize(" " + ean + "\r\n") == canonical, "EAN13 normalization");
        Check(BarcodeNormalizer.Normalize("036000291452") == "00036000291452", "UPC normalization");
        Check(BarcodeNormalizer.Normalize("96385074") == "00000096385074", "EAN8 normalization");
        Check(BarcodeNormalizer.Normalize("00123") == "00123", "Local leading zeros retained");
        Reject<ArgumentException>(() => BarcodeNormalizer.Normalize("4006381333932"), "Invalid GTIN checksum");
        Reject<ArgumentException>(() => BarcodeNormalizer.Normalize("A B"), "Embedded whitespace rejected");
        long id = session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new("Item", "PCS", 100, false, "ITEM", ean));
        Check(session.SearchStagedProducts(a, x.LocationId, ean).Single().Id == id &&
              session.SearchStagedProducts(a, x.LocationId, canonical).Single().Barcode == canonical, "Equivalent barcode exact search");
        Reject<SqliteException>(() => session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new("Duplicate", "BOX", 100, false, null, canonical)), "Equivalent barcode duplicate rollback");
        Reject<ArgumentException>(() => session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new("SKU collision", "PCS", 100, false, ean)), "SKU conflicts with barcode");
        session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new("SKU item", "PCS", 100, false, "036000291452"));
        Reject<ArgumentException>(() => session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new("Code collision", "PCS", 100, false, null, "00036000291452")), "Barcode conflicts with equivalent SKU");
        long local = session.CreateStagedProduct(a, x.LocationId, x.SettingsRevision, new("Local", "PCS", null, false, null, "00123"));
        Check(session.SearchStagedProducts(a, x.LocationId, "00123").Single().Id == local &&
              session.SearchStagedProducts(a, x.LocationId, "123").Count == 0, "Local barcode exact leading zeros");
        long other = session.CreateStagedProduct(b, y.LocationId, y.SettingsRevision, new("Other", "PCS", 200, false, null, ean));
        Check(session.SearchStagedProducts(b, y.LocationId, ean).Single().Id == other &&
              session.SearchStagedProducts(a, x.LocationId, ean).Single().Id == id, "Barcode scoped across businesses");
        using var db = LocalDatabase.Open(path);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Products;";
        Check(Convert.ToInt64(cmd.ExecuteScalar()) == 4, "Failed barcode save leaves no orphan product");
        cmd.CommandText = "SELECT COUNT(*) FROM ProductCodes WHERE ProductUnitId IS NOT NULL;";
        Check(Convert.ToInt64(cmd.ExecuteScalar()) == 3, "Barcode attached to base unit");
        cmd.CommandText = "SELECT COUNT(*) FROM Products WHERE VerifiedGtin IS NOT NULL;";
        Check(Convert.ToInt64(cmd.ExecuteScalar()) == 0, "Checksum is not verified global identity");
        cmd.CommandText = "PRAGMA foreign_key_check;";
        Check(cmd.ExecuteScalar() is null, "Barcode foreign keys");
    }

    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("FAIL " + name);
        Console.WriteLine("PASS " + name);
    }
    private static void Reject<T>(Action action, string name) where T : Exception
    {
        try { action(); }
        catch (T) { Check(true, name); return; }
        throw new Exception("Expected rejection: " + name);
    }
}
