using BusinessLite.Core.Parties;
using System.Diagnostics.CodeAnalysis;
using BusinessLite.Core.Products;

namespace BusinessLite.Core.Setup;

// In-process development workspace only. Not an operational authorization token.
// Owns role transitions and disposes preview sessions when the active workspace changes.
public sealed class DevelopmentWorkspace : IDisposable
{
    private bool disposed;
    private DeveloperSetup.Session? developerSession;
    internal bool DeveloperSessionExpired => developerSession?.IsExpired == true;

    private readonly Func<bool> licenceValid;
    private const string PurchaseFailure = "Purchase outcome not confirmed. Check pending purchases before retrying.";
    private const string InventoryFailure = "Inventory outcome not confirmed. Check pending stock operations before retrying.";
    private const string SaleFailure = "Checkout outcome not confirmed. Resolve the pending checkout before another sale.";

    public DevelopmentWorkspace(string databasePath) : this(databasePath, () => false) { }

    internal DevelopmentWorkspace(string databasePath, Func<bool> licenceValid)
    {
        DatabasePath = Path.GetFullPath(databasePath);
        this.licenceValid = licenceValid;
    }

    public string DatabasePath { get; }
    public bool DeveloperSignedIn { get; private set; }
    public string DeveloperUsername { get; private set; } = "";
    public bool OwnerMode { get; private set; }
    public OwnerPreviewSession? OwnerSession { get; private set; }
    public OwnerBusinessPreview? SelectedBusiness { get; private set; }

    // This is a UI availability check, not authorization. Each catalogue operation
    // still revalidates the captured session and scope inside its database transaction.
    public bool HasProductScope =>
        !disposed && OwnerMode && !DeveloperSignedIn &&
        OwnerSession is not null && SelectedBusiness is not null;

    public ProductOperationResult<IReadOnlyList<StagedProduct>> SearchProducts(string query)
    {
        if (!TryGetBusinessContext(out var session, out var scope))
            return new(Array.Empty<StagedProduct>(), ProductOperationError.AccessDenied,
                "Owner access denied or expired.");

        return ProductApplicationService.Search(session, scope, query);
    }

    public Task<ProductOperationResult<IReadOnlyList<StagedProduct>>> SearchProductsAsync(string query)
    {
        if (!TryGetBusinessContext(out var session, out var scope))
            return Task.FromResult(new ProductOperationResult<IReadOnlyList<StagedProduct>>(
                Array.Empty<StagedProduct>(), ProductOperationError.AccessDenied,
                "Owner access denied or expired."));

        return Task.Run(() => ProductApplicationService.Search(session, scope, query));
    }

    public Task<ProductOperationResult<long>> SaveProductAsync(
        NewStagedProduct? input, StagedProduct? existing, long? pricePaise)
    {
        if (!TryGetBusinessContext(out var session, out var scope))
            return Task.FromResult(new ProductOperationResult<long>(
                0, ProductOperationError.AccessDenied, "Owner access denied or expired. Sign in again."));

        return Task.Run(() => ProductApplicationService.Save(session, scope, input, existing, pricePaise));
    }

    public Task<ProductOperationResult<StagedUnitEditorData?>> LoadProductUnitsAsync(long listingId)
    {
        if (!TryGetBusinessContext(out var session, out var scope))
            return Task.FromResult(new ProductOperationResult<StagedUnitEditorData?>(null,
                ProductOperationError.AccessDenied, "Owner access denied or expired."));
        return Task.Run(() => RunCatalogueOperation<StagedUnitEditorData?>(() =>
            session.ReadUnitEditorSnapshot(scope.BusinessId, scope.LocationId, listingId), null, UnitConflict, UnitFailure));
    }

    public Task<ProductOperationResult<long>> ChangeProductUnitsAsync(StagedProduct product,
        IReadOnlyList<AlternateUnitDraft> additions, long? retireUnitId)
    {
        if (!TryGetBusinessContext(out var session, out var scope))
            return Task.FromResult(new ProductOperationResult<long>(0,
                ProductOperationError.AccessDenied, "Owner access denied or expired."));
        return Task.Run(() => RunCatalogueOperation(() => session.ChangeStagedProductUnits(
            scope.BusinessId, scope.LocationId, scope.SettingsRevision, product.Id, product.Revision,
            additions, retireUnitId), 0L, UnitConflict, UnitFailure));
    }

    public Task<ProductOperationResult<long>> ChangeUnitBarcodeAsync(StagedProduct product,
        long unitId, string barcode, bool remove)
    {
        if (!TryGetBusinessContext(out var session, out var scope))
            return Task.FromResult(new ProductOperationResult<long>(0, ProductOperationError.AccessDenied,
                "Owner access denied or expired."));
        return Task.Run(() => RunCatalogueOperation(() => remove
            ? session.RemoveStagedUnitBarcode(scope.BusinessId, scope.LocationId, scope.SettingsRevision,
                product.Id, product.Revision, unitId, barcode)
            : session.AddStagedUnitBarcode(scope.BusinessId, scope.LocationId, scope.SettingsRevision,
                product.Id, product.Revision, unitId, barcode), 0L, UnitConflict, UnitFailure));
    }

    public Task<ProductOperationResult<long>> ChangeUnitPriceAsync(StagedProduct product, long unitId, long? price)
    {
        if (!TryGetBusinessContext(out var session, out var scope))
            return Task.FromResult(new ProductOperationResult<long>(0, ProductOperationError.AccessDenied,
                "Owner access denied or expired."));
        return Task.Run(() => RunCatalogueOperation(() => session.UpdateStagedUnitPrice(
            scope.BusinessId, scope.LocationId, scope.SettingsRevision, product.Id, product.Revision,
            unitId, price), 0L, UnitConflict, UnitFailure));
    }

    public Task<ProductOperationResult<IReadOnlyList<PartyContact>>> SearchPartiesAsync(
        OwnerBusinessPreview expectedScope, string query, bool includeInactive, int offset)
    {
        if (!TryGetBusinessContext(out var session, out var scope) || scope != expectedScope)
            return Task.FromResult(new ProductOperationResult<IReadOnlyList<PartyContact>>(
                Array.Empty<PartyContact>(), ProductOperationError.AccessDenied, "Business selection changed."));
        return Task.Run(() => RunCatalogueOperation(() => session.SearchStagedParties(scope.BusinessId, scope.LocationId,
            query, includeInactive, 51, offset), (IReadOnlyList<PartyContact>)Array.Empty<PartyContact>(), ContactConflict, ContactFailure));
    }

    public Task<ProductOperationResult<long>> SavePartyAsync(OwnerBusinessPreview expectedScope,
        PartyContact? existing, PartyDraft draft)
    {
        if (!TryGetBusinessContext(out var session, out var scope) || scope != expectedScope)
            return Task.FromResult(new ProductOperationResult<long>(0, ProductOperationError.AccessDenied,
                "Business selection changed."));
        return Task.Run(() => RunCatalogueOperation(() => existing is null
            ? session.CreateStagedParty(scope.BusinessId, scope.LocationId, scope.SettingsRevision, draft)
            : session.UpdateStagedParty(scope.BusinessId, scope.LocationId, scope.SettingsRevision,
                existing.Id, existing.Revision, draft), 0L, ContactConflict, ContactFailure));
    }

    internal Task<ProductOperationResult<IReadOnlyList<PartyContact>>> SearchCheckoutCustomersAsync(
        OwnerBusinessPreview expected, string query)
        => RunScopedOperation(expected, (session, scope) =>
            session.SearchCheckoutCustomers(scope.BusinessId, scope.LocationId, query),
            (IReadOnlyList<PartyContact>)Array.Empty<PartyContact>(), "Customer search unavailable. Try again.");

    internal Task<ProductOperationResult<string?>> ReadPrinterAsync(OwnerBusinessPreview expected)
        => RunScopedOperation<string?>(expected, (session, scope) => session.ReadPrinter(scope),
            null, "Printer settings unavailable. Try again.");

    internal Task<ProductOperationResult<bool>> SavePrinterAsync(OwnerBusinessPreview expected, string printer)
        => RunScopedOperation(expected, (session, scope) => session.SavePrinter(scope, printer),
            false, "Printer settings could not be confirmed. Reload settings before retrying.");

    internal Task<ProductOperationResult<IReadOnlyList<InvoiceListRow>>> ReadInvoiceHistoryAsync(OwnerBusinessPreview expected, long beforeId)
        => RunScopedOperation(expected, (session, scope) => session.ReadInvoiceHistory(scope, beforeId),
            (IReadOnlyList<InvoiceListRow>)Array.Empty<InvoiceListRow>(), "Invoice history unavailable. Try again.");

    internal Task<ProductOperationResult<OrderRegisterPage?>> ReadOrderRegisterAsync(OwnerBusinessPreview expected, long before, string search, string payment, DateOnly? from = null, DateOnly? to = null)
        => RunScopedOperation<OrderRegisterPage?>(expected, (session, scope) => session.ReadOrderRegister(scope, before, search, payment, from, to),
            null, "Order register unavailable. Try again.");

    internal Task<ProductOperationResult<CashRegisterState?>> ReadCashRegisterAsync(OwnerBusinessPreview expected)
        => RunScopedOperation<CashRegisterState?>(expected, (session, scope) => session.ReadCashRegister(scope), null, "Cash register unavailable.");

    internal Task<ProductOperationResult<CashRegisterState?>> OpenCashRegisterAsync(OwnerBusinessPreview expected, long opening)
        => RunScopedOperation<CashRegisterState?>(expected, (session, scope) => session.OpenCashRegister(scope, opening), null, "Opening not confirmed. Refresh register.");

    internal Task<ProductOperationResult<CashRegisterState?>> MoveCashAsync(OwnerBusinessPreview expected,
        long id, long expectedCash, string key, long amount, bool cashIn, string reason)
        => RunScopedOperation<CashRegisterState?>(expected,
            (session, scope) => session.MoveCash(scope, id, expectedCash, key, amount, cashIn, reason),
            null, "Cash movement not confirmed. Refresh and reconcile physical cash before retrying.");

    internal Task<ProductOperationResult<CashRegisterState?>> CloseCashRegisterAsync(OwnerBusinessPreview expected, long id, long cash, long counted)
        => RunScopedOperation<CashRegisterState?>(expected, (session, scope) => session.CloseCashRegister(scope, id, cash, counted), null, "Closing not confirmed. Refresh register.");

    internal Task<ProductOperationResult<OrderCollectionState?>> ReadOrderCollectionAsync(OwnerBusinessPreview expected, long documentId)
        => RunScopedOperation<OrderCollectionState?>(expected, (session, scope) => session.ReadOrderCollection(scope, documentId),
            null, "Customer invoice unavailable or requires reconciliation.");

    internal Task<ProductOperationResult<BusinessLite.Core.Parties.PartyPaymentReceipt?>> CollectOrderPaymentAsync(
        OwnerBusinessPreview expected, long partyId, long documentId, string key, long amount, long outstanding, string method, bool confirmed)
        => RunScopedOperation<BusinessLite.Core.Parties.PartyPaymentReceipt?>(expected,
            (session, scope) => session.CollectOrderPayment(scope, partyId, documentId, key, amount, outstanding, method, confirmed),
            null, "Collection not confirmed. Check the refreshed balance before accepting another payment.");

    internal Task<ProductOperationResult<EssentialSalesReport?>> ReadEssentialSalesReportAsync(OwnerBusinessPreview expected, DateOnly from, DateOnly to,
        ReportSection section = ReportSection.All)
        => RunScopedOperation<EssentialSalesReport?>(expected, (session, scope) => session.ReadEssentialSalesReport(scope, from, to, section),
            null, "Sales report unavailable. Review financial records.");

    internal Task<ProductOperationResult<IReadOnlyList<StagedProduct>>> SearchExchangeProductsAsync(OwnerBusinessPreview expected, string query)
        => RunScopedOperation(expected, (session, scope) => session.SearchStagedProducts(scope.BusinessId, scope.LocationId, query),
            (IReadOnlyList<StagedProduct>)Array.Empty<StagedProduct>(), "Exchange catalogue unavailable.");

    internal Task<ProductOperationResult<PosPreviewProduct?>> ReadExchangeProductAsync(OwnerBusinessPreview expected, long id)
        => RunScopedOperation<PosPreviewProduct?>(expected, (session, scope) => session.ReadPosPreviewProduct(scope.BusinessId, scope.LocationId, id),
            null, "Replacement product unavailable.");

    internal Task<ProductOperationResult<StagedBarcodeMatch?>> ScanExchangeProductAsync(OwnerBusinessPreview expected, string barcode)
        => RunScopedOperation<StagedBarcodeMatch?>(expected, (session, scope) => session.ScanPosPreview(scope.BusinessId, scope.LocationId, barcode),
            null, "Replacement barcode unavailable.");

    internal Task<ProductOperationResult<ExchangeReceipt?>> PostExchangeAsync(OwnerBusinessPreview expected, string key, long documentId,
        int? lineNumber, long? quantity, long? priorQuantity, long net, long received,
        IReadOnlyList<PosPreviewLine> replacements, long total, long cash, long upi, bool confirmed, string reason)
        => RunScopedOperation<ExchangeReceipt?>(expected, (session, scope) => session.PostOperationalExchange(scope, key, documentId,
            lineNumber, quantity, priorQuantity, net, received, replacements, total, cash, upi, confirmed, reason),
            null, "Exchange not confirmed. Resolve pending checkout in POS before retrying.");

    internal Task<ProductOperationResult<long>> ReturnFullSaleAsync(OwnerBusinessPreview expected,
        long documentId, long cash, long upi, string reason, int? lineNumber = null, long? expectedNet = null, long? expectedReceived = null,
        long? quantityTicks = null, long? expectedReturnedTicks = null)
        => RunScopedOperation(expected, (session, scope) => session.ReturnFullSale(scope, documentId, cash, upi, reason, lineNumber, expectedNet, expectedReceived, quantityTicks, expectedReturnedTicks),
            0L, "Return not confirmed. Reopen order and reconcile before retrying.");

    internal Task<ProductOperationResult<long>> ReverseOrderCollectionAsync(OwnerBusinessPreview expected,
        long documentId, long paymentId, long outstanding, string reason)
        => RunScopedOperation(expected, (session, scope) => session.ReverseOrderCollection(scope, documentId, paymentId, outstanding, reason),
            0L, "Correction not confirmed. Reopen payment history and reconcile before retrying.");

    internal Task<ProductOperationResult<OrderPaymentHistory?>> ReadOrderPaymentHistoryAsync(OwnerBusinessPreview expected, long id)
        => RunScopedOperation<OrderPaymentHistory?>(expected, (session, scope) => session.ReadOrderPaymentHistory(scope, id),
            null, "Payment history unavailable or requires reconciliation.");

    internal Task<ProductOperationResult<InvoiceSnapshot?>> ReadPostedInvoiceAsync(OwnerBusinessPreview expected, long id)
        => RunScopedOperation<InvoiceSnapshot?>(expected, (session, scope) => session.ReadPostedInvoice(scope, id),
            null, "Invoice unavailable. Try again.");

    // Capture and check the selected business before dispatching database work.
    // The session operation still enforces authorization inside its transaction.
    private Task<ProductOperationResult<T>> RunScopedOperation<T>(OwnerBusinessPreview expected,
        Func<OwnerPreviewSession, OwnerBusinessPreview, T> action, T fallback, string failureMessage)
    {
        if (!TryGetBusinessContext(out var session, out var scope) || scope != expected)
            return Task.FromResult(new ProductOperationResult<T>(fallback, ProductOperationError.AccessDenied, "Business selection changed."));
        return Task.Run(() => RunBusinessOperation(() => action(session, scope), fallback, failureMessage));
    }

    internal Task<ProductOperationResult<PosCataloguePage?>> ReadPosCatalogueAsync(OwnerBusinessPreview expected,
        long? categoryId, string search, int categoryOffset, int productOffset, string? brand = null, bool popular = false,
        IReadOnlyList<long>? favouriteIds = null)
        => RunScopedOperation<PosCataloguePage?>(expected, (session, scope) => session.ReadPosCatalogue(
            scope.BusinessId, scope.LocationId, categoryId, search, categoryOffset, productOffset, brand, popular, favouriteIds), null, "Catalogue unavailable.");

    internal Task<ProductOperationResult<byte[]?>> ReadMasterImageAsync(OwnerBusinessPreview expected, MasterImageKind kind, long id)
        => RunScopedOperation<byte[]?>(expected, (session, scope) => session.ReadMasterImage(scope.BusinessId, scope.LocationId, kind, id),
            null, "Photo unavailable.");

    internal Task<ProductOperationResult<bool>> SaveMasterImageAsync(OwnerBusinessPreview expected, MasterImageKind kind, long id, byte[]? content)
        => RunScopedOperation(expected, (session, scope) => session.SaveMasterImage(scope.BusinessId, scope.LocationId,
            scope.SettingsRevision, kind, id, content), false, "Photo save could not be confirmed.");

    internal Task<ProductOperationResult<IReadOnlyList<CategoryMasterRow>>> ReadCategoryMasterAsync(OwnerBusinessPreview expected)
        => RunScopedOperation(expected, (session, scope) => session.ReadCategoryMaster(scope.BusinessId, scope.LocationId),
            (IReadOnlyList<CategoryMasterRow>)Array.Empty<CategoryMasterRow>(), "Category master unavailable.");

    internal Task<ProductOperationResult<long>> SaveCategoryMasterAsync(OwnerBusinessPreview expected,
        CategoryMasterRow? current, long? parentId, string name, bool active)
        => RunScopedOperation(expected, (session, scope) => session.SaveCategoryMaster(scope.BusinessId, scope.LocationId,
            scope.SettingsRevision, current, parentId, name, active), 0L, "Category save could not be confirmed. Refresh before retrying.");

    internal Task<ProductOperationResult<PosPreviewProduct?>> ReadPurchaseProductAsync(OwnerBusinessPreview expected, long id)
        => RunScopedOperation<PosPreviewProduct?>(expected, (session, scope) => session.ReadPurchaseProduct(scope, id), null, "Purchase product unavailable. Try again.");

    internal Task<ProductOperationResult<PurchaseItemInfo?>> ReadPurchaseItemInfoAsync(OwnerBusinessPreview expected, long id, long unitId)
        => RunScopedOperation<PurchaseItemInfo?>(expected, (session, scope) => session.ReadPurchaseItemInfo(scope, id, unitId), null, "Purchase item details unavailable. Try again.");

    internal Task<ProductOperationResult<IReadOnlyList<PartyContact>>> SearchPurchaseSuppliersAsync(OwnerBusinessPreview expected, string term)
        => RunScopedOperation(expected, (session, scope) => session.SearchPurchaseSuppliers(scope, term),
            (IReadOnlyList<PartyContact>)Array.Empty<PartyContact>(), "Supplier search unavailable. Try again.");

    internal Task<ProductOperationResult<IReadOnlyList<InvoiceListRow>>> ReadPurchaseHistoryAsync(OwnerBusinessPreview expected)
        => RunScopedOperation(expected, (session, scope) => session.ReadPurchaseHistory(scope),
            (IReadOnlyList<InvoiceListRow>)Array.Empty<InvoiceListRow>(), "Purchase history unavailable. Try again.");

    internal Task<ProductOperationResult<PendingPurchase?>> ResolvePurchaseAsync(OwnerBusinessPreview expected)
        => RunScopedOperation<PendingPurchase?>(expected, (session, scope) => session.ResolvePendingPurchase(scope), null, PurchaseFailure);

    internal Task<ProductOperationResult<PendingPurchase?>> PostPurchaseAsync(OwnerBusinessPreview expected,
        IReadOnlyList<ReceiptInput> lines, long total, long? supplier, string? reference, long cash, long upi, bool confirmed, bool credit)
    {
        var snapshot = lines.ToArray();
        return RunScopedOperation<PendingPurchase?>(expected, (session, scope) =>
            session.PostOperationalPurchase(scope, snapshot, total, supplier, reference, cash, upi, confirmed, credit), null, PurchaseFailure);
    }

    internal Task<ProductOperationResult<bool>> AcknowledgePurchaseAsync(OwnerBusinessPreview expected, PendingPurchase pending)
        => RunScopedOperation(expected, (session, scope) => session.AcknowledgePendingPurchase(scope, pending), false, PurchaseFailure);

    internal Task<ProductOperationResult<IReadOnlyList<InventoryRow>>> ReadInventoryAsync(OwnerBusinessPreview expected, string query, long after)
        => RunScopedOperation(expected, (session, scope) => session.ReadInventory(scope, query, after),
            (IReadOnlyList<InventoryRow>)Array.Empty<InventoryRow>(), "Stock list unavailable. Try again.");

    internal Task<ProductOperationResult<IReadOnlyList<InventoryMovement>>> ReadInventoryMovementsAsync(OwnerBusinessPreview expected, long id)
        => RunScopedOperation(expected, (session, scope) => session.ReadInventoryMovements(scope, id),
            (IReadOnlyList<InventoryMovement>)Array.Empty<InventoryMovement>(), "Stock movement history unavailable. Try again.");

    internal Task<ProductOperationResult<PendingOpening?>> ResolveOpeningAsync(OwnerBusinessPreview expected)
        => RunScopedOperation<PendingOpening?>(expected, (session, scope) => session.ResolveOpening(scope), null, InventoryFailure);

    internal Task<ProductOperationResult<PendingOpening?>> PostOpeningAsync(OwnerBusinessPreview expected, ReceiptInput line)
        => RunScopedOperation<PendingOpening?>(expected, (session, scope) => session.PostOpening(scope, line), null, InventoryFailure);

    internal Task<ProductOperationResult<bool>> AcknowledgeOpeningAsync(OwnerBusinessPreview expected, PendingOpening pending)
        => RunScopedOperation(expected, (session, scope) => session.AcknowledgeOpening(scope, pending), false, InventoryFailure);

    internal Task<ProductOperationResult<PendingAdjustment?>> ResolveAdjustmentAsync(OwnerBusinessPreview expected)
        => RunScopedOperation<PendingAdjustment?>(expected, (session, scope) => session.ResolveAdjustment(scope), null, InventoryFailure);

    internal Task<ProductOperationResult<PendingAdjustment?>> PostAdjustmentAsync(OwnerBusinessPreview expected,
        InventoryRow row, long counted, string reason, long? cost)
        => RunScopedOperation<PendingAdjustment?>(expected, (session, scope) => session.PostAdjustment(scope, row, counted, reason, cost), null, InventoryFailure);

    internal Task<ProductOperationResult<bool>> AcknowledgeAdjustmentAsync(OwnerBusinessPreview expected, PendingAdjustment pending)
        => RunScopedOperation(expected, (session, scope) => session.AcknowledgeAdjustment(scope, pending), false, InventoryFailure);

    internal Task<ProductOperationResult<PendingSale?>> ResolveSaleAsync(OwnerBusinessPreview expected)
        => RunScopedOperation<PendingSale?>(expected, (session, scope) => session.ResolvePendingSale(scope), null, SaleFailure);

    internal Task<ProductOperationResult<PendingSale?>> PostSaleAsync(OwnerBusinessPreview expected,
        IReadOnlyList<PosPreviewLine> lines, long total, long cash, long upi, long tender, bool confirmed,
        long? customerId = null, DateOnly? dueDate = null)
    {
        if (!TryGetBusinessContext(out var session, out var scope) || scope != expected)
            return Task.FromResult(new ProductOperationResult<PendingSale?>(null, ProductOperationError.AccessDenied,
                "Business selection changed."));
        var snapshot = lines.ToArray();
        return Task.Run(() => RunBusinessOperation<PendingSale?>(() =>
            session.PostOperationalSale(scope, snapshot, total, cash, upi, tender, confirmed, customerId, dueDate, rejectPending: true), null, SaleFailure));
    }

    internal Task<ProductOperationResult<bool>> AcknowledgeSaleAsync(OwnerBusinessPreview expected, PendingSale pending)
        => RunScopedOperation(expected, (session, scope) =>
        {
            session.AcknowledgePendingSale(scope, pending);
            return true;
        }, false, SaleFailure);

    private static ProductOperationResult<T> RunBusinessOperation<T>(Func<T> action, T fallback, string failureMessage)
    {
        try { return new(action(), ProductOperationError.None, null); }
        catch (UnauthorizedAccessException ex)
        {
            return new(fallback, ProductOperationError.AccessDenied, ex.Message);
        }
        catch (ArgumentException ex)
        {
            return new(fallback, ProductOperationError.InvalidInput, ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return new(fallback, ProductOperationError.Unavailable, ex.Message);
        }
        catch (Exception ex)
        {
            BusinessLite.Core.Diagnostics.LocalDiagnostics.Record(
                BusinessLite.Core.Diagnostics.DiagnosticOperation.ProductSave, ex);
            return new(fallback, ProductOperationError.Unavailable, failureMessage);
        }
    }

    public Task<ProductOperationResult<PosSettlement?>> ValidatePosPreviewCheckoutAsync(
        IReadOnlyList<PosPreviewLine> lines, long expectedTotal, long cash, long upi, long tender, bool upiConfirmed,
        long? customerId = null, DateOnly? dueDate = null, bool roundCash = false)
    {
        if (!TryGetBusinessContext(out var session, out var scope))
            return Task.FromResult(new ProductOperationResult<PosSettlement?>(null,
                ProductOperationError.AccessDenied, "Owner access denied or expired."));
        var snapshot = lines.ToArray();
        return Task.Run(() => RunBusinessOperation<PosSettlement?>(() =>
            session.ValidatePosPreviewCheckout(scope.BusinessId, scope.LocationId, scope.SettingsRevision,
                snapshot, expectedTotal, cash, upi, tender, upiConfirmed, customerId, dueDate, roundCash), null, SaleFailure));
    }

    public Task<ProductOperationResult<PosPreviewProduct?>> ReadPosPreviewProductAsync(long listingId)
    {
        if (!TryGetBusinessContext(out var session, out var scope))
            return Task.FromResult(new ProductOperationResult<PosPreviewProduct?>(null,
                ProductOperationError.AccessDenied, "Owner access denied or expired."));
        return Task.Run(() => RunCatalogueOperation<PosPreviewProduct?>(() =>
            session.ReadPosPreviewProduct(scope.BusinessId, scope.LocationId, listingId), null, UnitConflict, UnitFailure));
    }

    public Task<ProductOperationResult<StagedBarcodeMatch?>> ScanPosPreviewAsync(string barcode)
    {
        if (!TryGetBusinessContext(out var session, out var scope))
            return Task.FromResult(new ProductOperationResult<StagedBarcodeMatch?>(null,
                ProductOperationError.AccessDenied, "Owner access denied or expired."));
        return Task.Run(() => RunCatalogueOperation(() =>
            session.ScanPosPreview(scope.BusinessId, scope.LocationId, barcode), (StagedBarcodeMatch?)null, UnitConflict, UnitFailure));
    }

    private const string UnitConflict = "Unit conflicts with existing data.";
    private const string UnitFailure = "Unit operation could not be confirmed. Reload the product before retrying.";
    private const string ContactConflict = "Contact conflicts with existing data.";
    private const string ContactFailure = "Contact operation could not be confirmed. Refresh the register before retrying.";

    private static ProductOperationResult<T> RunCatalogueOperation<T>(Func<T> action, T fallback,
        string conflictMessage, string failureMessage)
    {
        try { return new(action(), ProductOperationError.None, null); }
        catch (UnauthorizedAccessException)
        {
            return new(fallback, ProductOperationError.AccessDenied, "Owner access denied or expired.");
        }
        catch (ArgumentException ex)
        {
            return new(fallback, ProductOperationError.InvalidInput, ex.Message);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            BusinessLite.Core.Diagnostics.LocalDiagnostics.Record(
                BusinessLite.Core.Diagnostics.DiagnosticOperation.ProductSave, ex);
            return new(fallback, ProductOperationError.Constraint, conflictMessage);
        }
        catch (Exception ex)
        {
            BusinessLite.Core.Diagnostics.LocalDiagnostics.Record(
                BusinessLite.Core.Diagnostics.DiagnosticOperation.ProductSave, ex);
            return new(fallback, ProductOperationError.Unavailable, failureMessage);
        }
    }

    private bool TryGetBusinessContext(
        [NotNullWhen(true)] out OwnerPreviewSession? session,
        [NotNullWhen(true)] out OwnerBusinessPreview? scope)
    {
        session = OwnerSession;
        scope = SelectedBusiness;
        return !disposed && OwnerMode && !DeveloperSignedIn && session is not null && scope is not null;
    }

    public void Reset()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ClearState();
    }

    public bool BeginOwnerLogin()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (DeveloperSignedIn || !File.Exists(DatabasePath)) return false;
        ClearState();
        OwnerMode = true;
        return true;
    }

    public bool SignInDeveloper(string username, string password)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (OwnerMode || DeveloperSignedIn) return false;
        developerSession = DeveloperSetup.Session.SignIn(DatabasePath, username, password);
        if (developerSession is null) return false;
        DeveloperUsername = username;
        DeveloperSignedIn = true;
        return true;
    }

    public void SignInOwner(string username, string password)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!OwnerMode || DeveloperSignedIn || OwnerSession is not null)
            throw new UnauthorizedAccessException("Owner sign-in is not available.");
        OwnerSession = OwnerAccess.SignIn(DatabasePath, username, password, licenceValid);
    }

    public IReadOnlyList<OwnerBusinessPreview> ListOwnerBusinesses()
    {
        SelectedBusiness = null;
        return RequireOwnerSession().ListBusinesses();
    }

    public OwnerBusinessPreview SelectOwnerBusiness(long businessId, long locationId)
    {
        SelectedBusiness = null;
        return SelectedBusiness = RequireOwnerSession().SelectBusiness(businessId, locationId);
    }

    public void Commission(string username, string displayName, string password)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (DeveloperSignedIn || OwnerMode)
            throw new UnauthorizedAccessException("Commissioning requires a signed-out workspace.");
        DeveloperSetup.Commission(DatabasePath, username, displayName, password);
    }

    public bool ConfirmDeveloper(string password)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return DeveloperSignedIn && !OwnerMode &&
            DeveloperSetup.VerifyDeveloper(DatabasePath, DeveloperUsername, password);
    }

    public string CreateDatabaseStudioCopy(string developerPassword, string destinationFolder)
    {
        RequireDeveloper();
        return DeveloperSetup.CreateDatabaseStudioCopy(DatabasePath, DeveloperUsername,
            developerPassword, destinationFolder);
    }

    public long StageBusiness(string developerPassword, string businessName, string businessType,
        ShopProfile profile, string ownerUsername, string ownerName, string ownerPassword,
        bool useExistingOwner = false)
    {
        RequireDeveloper();
        return DeveloperSetup.StageBusiness(DatabasePath, DeveloperUsername, developerPassword,
            businessName, businessType, profile, ownerUsername, ownerName, ownerPassword, useExistingOwner);
    }

    internal DeveloperOverview ReadDeveloperOverview(string developerPassword)
    {
        RequireDeveloper();
        return DeveloperSetup.ReadOverview(DatabasePath, DeveloperUsername, developerPassword);
    }

    public List<StagedShop> ListStagedBusinesses(string developerPassword)
    {
        RequireDeveloper();
        return DeveloperSetup.ListStagedBusinesses(DatabasePath, DeveloperUsername, developerPassword);
    }

    public List<StagedShop> SaveModulesAndRefresh(string developerPassword, StagedShop shop,
        ShopModules modules, string ownerUsername, string ownerPassword)
    {
        RequireDeveloper();
        return DeveloperSetup.SaveStagedModulesAndRead(DatabasePath, DeveloperUsername, developerPassword,
            shop.Id, shop.Revision, modules, ownerUsername, ownerPassword);
    }

    internal void CheckDeveloperSession()
    {
        var session = RequireDeveloperSession();
        using var db = BusinessLite.Core.Database.LocalDatabase.Open(DatabasePath);
        using var tx = db.BeginTransaction(deferred: true);
        session.Authorize(db, tx);
        tx.Commit();
    }

    internal DeveloperOverview ReadDeveloperOverview()
        => DeveloperSetup.ReadOverview(DatabasePath, RequireDeveloperSession().Authorize);

    internal List<StagedShop> ListStagedBusinesses()
        => DeveloperSetup.ListStagedBusinesses(DatabasePath, RequireDeveloperSession().Authorize);

    internal long StageBusiness(string businessName, string businessType, ShopProfile profile,
        string ownerUsername, string ownerName, string ownerPassword, bool useExistingOwner = false)
        => DeveloperSetup.StageBusiness(DatabasePath, RequireDeveloperSession().Authorize,
            businessName, businessType, profile, ownerUsername, ownerName, ownerPassword, useExistingOwner);

    internal long StageBusiness(string businessName, string businessType, ShopModules modules,
        string ownerUsername, string ownerName, string ownerPassword, bool useExistingOwner = false)
        => DeveloperSetup.StageBusiness(DatabasePath, RequireDeveloperSession().Authorize,
            businessName, businessType, modules, ownerUsername, ownerName, ownerPassword, useExistingOwner);

    internal List<StagedShop> SaveModulesAndRefresh(StagedShop shop, ShopModules modules,
        string ownerUsername, string ownerPassword)
        => DeveloperSetup.SaveStagedModulesAndRead(DatabasePath, RequireDeveloperSession().Authorize,
            shop.Id, shop.Revision, modules, ownerUsername, ownerPassword);

    internal List<StagedShop> CompleteBusiness(StagedShop shop, string ownerUsername, string ownerPassword)
        => DeveloperSetup.CompleteBusiness(DatabasePath, RequireDeveloperSession(), shop,
            ownerUsername, ownerPassword, licenceValid);

    internal string CreateDatabaseStudioCopy(string destinationFolder)
        => DeveloperSetup.CreateDatabaseStudioCopy(DatabasePath, RequireDeveloperSession().Authorize, destinationFolder);

    private DeveloperSetup.Session RequireDeveloperSession()
    {
        RequireDeveloper();
        if (developerSession is null || developerSession.IsExpired)
            throw new DeveloperSessionExpiredException();
        return developerSession;
    }

    private void RequireDeveloper()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!DeveloperSignedIn || OwnerMode)
            throw new UnauthorizedAccessException("Developer workspace access required.");
    }

    private OwnerPreviewSession RequireOwnerSession()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!OwnerMode || DeveloperSignedIn || OwnerSession is null)
            throw new UnauthorizedAccessException("Owner preview access denied.");
        return OwnerSession;
    }

    private void ClearState()
    {
        OwnerSession?.Dispose();
        OwnerSession = null;
        SelectedBusiness = null;
        developerSession?.Dispose();
        developerSession = null;
        DeveloperUsername = "";
        DeveloperSignedIn = false;
        OwnerMode = false;
    }

    public void Dispose()
    {
        if (disposed) return;
        ClearState();
        disposed = true;
    }
}

public sealed record StagedUnitEditorData(IReadOnlyList<StandardUnit> Available,
    IReadOnlyList<StagedProductUnit> Active, IReadOnlyList<StagedUnitBarcode> Barcodes)
{
    public long ProductRevision { get; init; }
    public long? BasePrice { get; init; }
}
