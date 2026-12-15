using BusinessLite.Core.Parties;
using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using BusinessLite.Core.Security;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

public sealed record StandardUnit(string Code, string Name, string Dimension, int TicksPerUnit)
{
    public override string ToString() => Code + " — " + Name;
}
public sealed record NewStagedProduct(string Name, string BaseUnitCode, long? SellingPricePaise,
    bool TrackStock = false, string? Sku = null, string? Barcode = null,
    IReadOnlyList<AlternateUnitDraft>? AlternateUnits = null, IReadOnlyList<string>? CategoryPath = null,
    string? Brand = null);
public sealed record StagedProduct(long Id, string Name, string BaseUnitCode, long? SellingPricePaise,
    bool TrackStock, string? Sku, long Revision, string? Barcode = null, long? CategoryId = null, string? Brand = null);

public sealed partial class OwnerPreviewSession
{
    public static IReadOnlyList<StandardUnit> StandardUnits { get; } = Array.AsReadOnly(new StandardUnit[]
    {
        new("PCS","Piece","Count",1),new("CUP","Cup","Count",1),
        new("KG","Kilogram","Mass",1000),new("G","Gram","Mass",1),new("QTL","Quintal","Mass",1000),
        new("LTR","Litre","Volume",1000),new("ML","Millilitre","Volume",1),
        new("MTR","Metre","Length",1000),new("CM","Centimetre","Length",1),
        new("BAG","Bag","Package",1),new("BOX","Box","Package",1),
        new("PACK","Pack","Package",1),new("DOZEN","Dozen","Package",1),
        new("TIN","Tin","Package",1),new("CASE","Case","Package",1),
        new("CARTON","Carton","Package",1),new("BUNDLE","Bundle","Package",1),
        new("STRIP","Strip","Package",1)
    });

    // The current database and session identity are rechecked INSIDE the same
    // transaction. Only explicitly enabled master-data writes can run after setup.
    private T ExecuteCatalogueTransaction<T>(long businessId, long locationId, long? expectedSettingsRevision, bool write,
        Func<SqliteConnection, SqliteTransaction, OwnerBusinessPreview, T> action, bool allowOperationalWrite = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(businessId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(locationId);
        lock (gate)
        {
            RequireActiveSession();
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: !write);
            var rows = OwnerScopeRepository.ReadScopes(db, tx, ownerId, businessId, locationId, installationId, securityRevision);
            if (rows.Count != 1)
            {
                closed = true;
                throw new UnauthorizedAccessException("Catalogue access denied.");
            }
            var scope = rows[0];
            bool completed = scope.InstallationSetupComplete && scope.BusinessSetupComplete;
            if (scope.InstallationSetupComplete || scope.BusinessSetupComplete)
            {
                if (scope.BusinessSetupComplete && write && (!completed || !allowOperationalWrite))
                    throw new InvalidOperationException("Staging changes are unavailable for completed setup.");
                if (!scope.InstallationSetupComplete || !licenceValid())
                    throw new UnauthorizedAccessException("This installation requires a valid licence.");
            }
            if (expectedSettingsRevision.HasValue && scope.SettingsRevision != expectedSettingsRevision.Value)
                throw new InvalidOperationException("Business settings changed; reload the workspace.");
            if (write && !completed && ProductRepository.HasPostedTransactions(db, tx, scope.BusinessId))
                throw new InvalidOperationException("Staging is unavailable after transactions exist.");
            T result = action(db, tx, scope);
            tx.Commit();
            lastAccess = System.Diagnostics.Stopwatch.GetTimestamp();
            return result;
        }
    }

    public long CreateStagedProduct(long businessId, long locationId, long expectedSettingsRevision, NewStagedProduct input)
    {
        ArgumentNullException.ThrowIfNull(input);
        string name = (input.Name ?? "").Trim();
        if (name.Length is < 1 or > 300) throw new ArgumentException("Enter a product name (1–300 characters).");
        string unitCode = (input.BaseUnitCode ?? "").Trim().ToUpperInvariant();
        var unit = StandardUnits.SingleOrDefault(u => u.Code == unitCode)
            ?? throw new ArgumentException("Select a standard base unit.");
        ValidatePrice(input.SellingPricePaise);
        string? sku = string.IsNullOrWhiteSpace(input.Sku) ? null : input.Sku.Trim().ToUpperInvariant();
        if (sku?.Length > 128) throw new ArgumentException("SKU is too long.");
        string? barcode = BarcodeNormalizer.Normalize(input.Barcode);
        var drafts = input.AlternateUnits?.ToArray();
        var categoryPath = input.CategoryPath?.ToArray();
        string? brand = string.IsNullOrWhiteSpace(input.Brand) ? null : input.Brand.Trim();
        if (brand?.Length > 200) throw new ArgumentException("Brand name is too long.");
        input = input with { CategoryPath = categoryPath, Brand = brand };
        return ExecuteCatalogueTransaction(businessId, locationId, expectedSettingsRevision, true, (db, tx, scope) =>
        {
            if (input.TrackStock && !scope.Modules.HasFlag(ShopModules.Inventory))
                throw new ArgumentException("Inventory is disabled for this business.");
            var alternateUnits = ProductUnitConversion.Validate(unit, drafts, StagedUnitMaster.ReadAvailable(db, tx));
            return ProductRepository.Create(db, tx, scope, input, unit, name, sku, barcode, alternateUnits);
        }, allowOperationalWrite: true);
    }

    public IReadOnlyList<StagedProduct> SearchStagedProducts(long businessId, long locationId, string search = "", int limit = 100)
    {
        if (limit is < 1 or > 200) throw new ArgumentOutOfRangeException(nameof(limit));
        string key = (search ?? "").Trim().ToUpperInvariant();
        if (key.Length > 300) throw new ArgumentException("Search is too long.");
        string exactCode = BarcodeNormalizer.TryCanonicalGtin(key) ?? key;
        string prefix = key.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%";
        return ExecuteCatalogueTransaction<IReadOnlyList<StagedProduct>>(businessId, locationId, null, false, (db, tx, scope) =>
        {
            return ProductRepository.Search(db, tx, scope, key, exactCode, prefix, limit);
        });
    }

    public IReadOnlyList<StandardUnit> ReadStagedAvailableUnits(long businessId, long locationId)
        => ExecuteCatalogueTransaction(businessId, locationId, null, false,
            (db, tx, scope) => StagedUnitMaster.ReadAvailable(db, tx));

    internal StagedUnitEditorData ReadUnitEditorSnapshot(long businessId, long locationId, long listingId)
        => ExecuteCatalogueTransaction(businessId, locationId, null, false, (db, tx, scope) =>
        {
            var product = ProductRepository.ReadPosPreview(db, tx, scope, listingId);
            return new StagedUnitEditorData(StagedUnitMaster.ReadAvailable(db, tx),
                product.Units, ProductRepository.ReadUnitBarcodes(db, tx, scope, listingId))
            { ProductRevision = product.Revision, BasePrice = product.BasePrice };
        });

    public IReadOnlyList<StagedProductUnit> ReadStagedProductUnits(long businessId, long locationId, long listingId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(listingId);
        return ExecuteCatalogueTransaction(businessId, locationId, null, false,
            (db, tx, scope) => ProductRepository.ReadUnits(db, tx, scope, listingId));
    }

    // Atomic unit edit; a replacement receives a new identity.
    public long ChangeStagedProductUnits(long businessId, long locationId, long expectedSettingsRevision,
        long listingId, long expectedProductRevision, IReadOnlyList<AlternateUnitDraft> additions,
        long? retireUnitId = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(listingId);
        ArgumentOutOfRangeException.ThrowIfNegative(expectedProductRevision);
        ArgumentNullException.ThrowIfNull(additions);
        if (retireUnitId is <= 0)
            throw new ArgumentOutOfRangeException(nameof(retireUnitId));
        if (additions.Count == 0 && !retireUnitId.HasValue)
            throw new ArgumentException("Add or retire at least one alternate unit.");
        if (additions.Count > 100)
            throw new ArgumentException("Configure at most 100 alternate units in one request.");

        var drafts = additions.ToArray();
        return ExecuteCatalogueTransaction(businessId, locationId, expectedSettingsRevision, true,
            (db, tx, scope) => ProductRepository.ChangeUnits(db, tx, scope, listingId,
                expectedProductRevision, retireUnitId, drafts), allowOperationalWrite: true);
    }

    public long AddStagedUnitBarcode(long businessId, long locationId, long expectedSettingsRevision,
        long listingId, long expectedProductRevision, long productUnitId, string barcode)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(listingId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productUnitId);
        ArgumentOutOfRangeException.ThrowIfNegative(expectedProductRevision);
        string code = BarcodeNormalizer.Normalize(barcode)
            ?? throw new ArgumentException("Enter a barcode.");
        return ExecuteCatalogueTransaction(businessId, locationId, expectedSettingsRevision, true,
            (db, tx, scope) => ProductRepository.AddUnitBarcode(db, tx, scope, listingId,
                expectedProductRevision, productUnitId, code), allowOperationalWrite: true);
    }

    public IReadOnlyList<StagedUnitBarcode> ReadStagedUnitBarcodes(long businessId, long locationId, long listingId)
        => ExecuteCatalogueTransaction(businessId, locationId, null, false,
            (db, tx, scope) => ProductRepository.ReadUnitBarcodes(db, tx, scope, listingId));

    public long RemoveStagedUnitBarcode(long businessId, long locationId, long expectedSettingsRevision,
        long listingId, long expectedProductRevision, long productUnitId, string barcode)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(listingId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productUnitId);
        ArgumentOutOfRangeException.ThrowIfNegative(expectedProductRevision);
        string code = BarcodeNormalizer.Normalize(barcode) ?? throw new ArgumentException("Enter a barcode.");
        return ExecuteCatalogueTransaction(businessId, locationId, expectedSettingsRevision, true,
            (db, tx, scope) => ProductRepository.RemoveUnitBarcode(db, tx, scope, listingId,
                expectedProductRevision, productUnitId, code));
    }

    public StagedBarcodeMatch? ResolveStagedBarcode(long businessId, long locationId, string barcode)
    {
        string code = BarcodeNormalizer.Normalize(barcode)
            ?? throw new ArgumentException("Enter a barcode.");
        return ExecuteCatalogueTransaction<StagedBarcodeMatch?>(businessId, locationId, null, false,
            (db, tx, scope) => ProductRepository.ResolveBarcode(db, tx, scope, code));
    }

    public PosSettlement ValidatePosPreviewCheckout(long businessId, long locationId, long expectedSettingsRevision,
        IReadOnlyList<PosPreviewLine> lines, long expectedTotal, long cash, long upi, long tender, bool upiConfirmed,
        long? customerId = null, DateOnly? dueDate = null, bool roundCash = false)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count is < 1 or > 200) throw new ArgumentException("Select 1–200 cart lines.");
        var snapshot = lines.ToArray();
        return ExecuteCatalogueTransaction(businessId, locationId, expectedSettingsRevision, false, (db, tx, scope) =>
        {
            var payment = ProductRepository.ValidatePosPreviewCheckout(db, tx, scope,
                snapshot, expectedTotal, cash, upi, tender, upiConfirmed, credit: dueDate.HasValue, roundCash: roundCash);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            if (customerId.HasValue)
            {
                if (!scope.Modules.HasFlag(ShopModules.Customer))
                    throw new InvalidOperationException("Customer module is disabled.");
                cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM Parties WHERE BusinessId=$b AND Id=$p AND Active=1 AND Role IN ('Customer','Both'));";
                cmd.Parameters.AddWithValue("$p", customerId.Value);
                if (Convert.ToInt64(cmd.ExecuteScalar()) != 1)
                    throw new ArgumentException("Select an active customer.");
                cmd.Parameters.RemoveAt("$p");
            }
            if (dueDate.HasValue)
            {
                cmd.CommandText = "SELECT TimeZoneId FROM Businesses WHERE Id=$b;";
                string zone = (string)(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Business timezone unavailable."));
                CustomerCreditPolicy.Validate(db, tx, scope, customerId, payment.OutstandingPaise,
                    BusinessDate.FromUtc(DateTime.UtcNow, zone), dueDate.Value);
            }
            return payment;
        });
    }

    public PosPreviewProduct ReadPosPreviewProduct(long businessId, long locationId, long listingId)
        => ExecuteCatalogueTransaction(businessId, locationId, null, false, (db, tx, scope) =>
        {
            RequireBilling(scope);
            return ProductRepository.ReadPosPreview(db, tx, scope, listingId);
        });

    public StagedBarcodeMatch? ScanPosPreview(long businessId, long locationId, string barcode)
    {
        string code = BarcodeNormalizer.Normalize(barcode) ?? throw new ArgumentException("Enter a barcode.");
        return ExecuteCatalogueTransaction<StagedBarcodeMatch?>(businessId, locationId, null, false, (db, tx, scope) =>
        {
            RequireBilling(scope);
            return ProductRepository.ResolveBarcode(db, tx, scope, code);
        });
    }

    private static void RequireBilling(OwnerBusinessPreview scope)
    {
        if (!scope.Modules.HasFlag(ShopModules.Billing))
            throw new InvalidOperationException("Billing is disabled for this business.");
    }

    public long UpdateStagedUnitPrice(long businessId, long locationId, long expectedSettingsRevision,
        long listingId, long expectedProductRevision, long productUnitId, long? sellingPricePaise)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(listingId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productUnitId);
        ArgumentOutOfRangeException.ThrowIfNegative(expectedProductRevision);
        ValidatePrice(sellingPricePaise);
        return ExecuteCatalogueTransaction(businessId, locationId, expectedSettingsRevision, true,
            (db, tx, scope) => ProductRepository.UpdateUnitPrice(db, tx, scope, listingId,
                expectedProductRevision, productUnitId, sellingPricePaise), allowOperationalWrite: true);
    }

    public long UpdateStagedPrice(long businessId, long locationId, long expectedSettingsRevision,
        long listingId, long expectedProductRevision, long? sellingPricePaise)
    {
        ValidatePrice(sellingPricePaise);
        return ExecuteCatalogueTransaction(businessId, locationId, expectedSettingsRevision, true, (db, tx, scope) =>
        {
            return ProductRepository.UpdatePrice(db, tx, scope, listingId, expectedProductRevision, sellingPricePaise);
        }, allowOperationalWrite: true);
    }

    private static void ValidatePrice(long? price)
    {
        if (price.HasValue && (price.Value < 1 || price.Value > 100000000000))
            throw new ArgumentOutOfRangeException(nameof(price), "Use a positive selling price in paise or leave it blank.");
    }

}
