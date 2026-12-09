using BusinessLite.Core.Database;
using BusinessLite.Core.Parties;
using BusinessLite.Core.Products;

namespace BusinessLite.Core.Setup;

internal sealed record PendingPurchase(string Key, IncomingReceipt? Receipt);
internal sealed record PurchaseItemInfo(long? LastRatePaise, string? LastDate, string? LastSupplier, decimal? Stock, string BaseUnit);

public sealed partial class OwnerPreviewSession
{
    internal PosPreviewProduct ReadPurchaseProduct(OwnerBusinessPreview expected, long id)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Purchase);
            return ExecuteCatalogueTransaction(scope.BusinessId, scope.LocationId, scope.SettingsRevision, false,
                (db, tx, current) => ProductRepository.ReadPosPreview(db, tx, current, id));
        }
    }

    internal PurchaseItemInfo ReadPurchaseItemInfo(OwnerBusinessPreview expected, long id, long unitId)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Purchase);
            return ExecuteCatalogueTransaction(scope.BusinessId, scope.LocationId, scope.SettingsRevision, false,
                (db, tx, current) =>
                {
                    var product = ProductRepository.ReadPosPreview(db, tx, current, id);
                    if (!product.Units.Any(u => u.Id == unitId))
                        throw new ArgumentException("Selected unit unavailable.");
                    var baseUnit = product.Units.Single(u => u.IsBase);
                    using var cmd = db.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.Parameters.AddWithValue("$b", current.BusinessId);
                    cmd.Parameters.AddWithValue("$l", current.LocationId);
                    cmd.Parameters.AddWithValue("$p", id);
                    cmd.Parameters.AddWithValue("$u", unitId);
                    cmd.CommandText = """
                        SELECT dl.RatePaise,d.BusinessDate,d.PartyNameSnapshot
                        FROM Documents d JOIN DocumentLines dl ON dl.BusinessId=d.BusinessId AND dl.DocumentId=d.Id
                        WHERE d.BusinessId=$b AND d.LocationId=$l AND d.Type='PurchaseInvoice' AND d.State='Posted'
                            AND dl.BusinessProductId=$p AND dl.ProductUnitId=$u
                        ORDER BY d.Id DESC,dl.LineNo DESC LIMIT 1;
                        """;
                    long? lastRate = null;
                    string? lastDate = null, lastSupplier = null;
                    using (var row = cmd.ExecuteReader())
                    {
                        if (row.Read())
                        {
                            lastRate = row.GetInt64(0);
                            lastDate = row.GetString(1);
                            lastSupplier = row.IsDBNull(2) ? null : row.GetString(2);
                        }
                    }
                    decimal? stock = null;
                    if (current.Modules.HasFlag(ShopModules.Inventory))
                    {
                        cmd.Parameters.RemoveAt("$u");
                        cmd.CommandText = "SELECT TrackStock FROM BusinessProducts WHERE BusinessId=$b AND Id=$p;";
                        if (Convert.ToInt64(cmd.ExecuteScalar()) == 1)
                        {
                            cmd.CommandText = "SELECT BaseTicks FROM StockBalances WHERE BusinessId=$b AND LocationId=$l AND BusinessProductId=$p;";
                            using var row = cmd.ExecuteReader();
                            stock = row.Read() ? (decimal)row.GetInt64(0) / baseUnit.TicksPerUnit : 0m;
                            if (row.Read()) stock = null; // Ambiguous stock epochs: do not display a misleading quantity.
                        }
                    }
                    return new PurchaseItemInfo(lastRate, lastDate, lastSupplier, stock, baseUnit.UnitCode);
                });
        }
    }

    internal IReadOnlyList<PartyContact> SearchPurchaseSuppliers(OwnerBusinessPreview expected, string query)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Purchase);
            return ExecuteCatalogueTransaction(scope.BusinessId, scope.LocationId, scope.SettingsRevision, false,
                (db, tx, current) => PartyRepository.Search(db, tx, current, query, false, 51, suppliersOnly: true));
        }
    }

    private string PurchaseMarker(OwnerBusinessPreview scope) => SaleMarker(scope).Replace(".pending-sale-", ".pending-purchase-");

    private PendingPurchase? ReadPurchasePending(OwnerBusinessPreview scope, string marker)
    {
        var pending = ReadPending(scope, marker, "PurchaseInvoice");
        if (pending is null) return null;
        return new(pending.Key, pending.Receipt is { } r ? new IncomingReceipt(r.Id, r.Series, r.Number, r.TotalPaise) : null);
    }

    internal PendingPurchase? ResolvePendingPurchase(OwnerBusinessPreview expected)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Purchase);
            string marker = PurchaseMarker(scope);
            using var fileLock = LockSaleMarker(marker);
            return ReadPurchasePending(scope, marker);
        }
    }

    internal PendingPurchase PostOperationalPurchase(OwnerBusinessPreview expected, IReadOnlyList<ReceiptInput> lines,
        long total, long? supplier, string? reference, long cash, long upi, bool confirmed, bool credit)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Purchase);
            string marker = PurchaseMarker(scope);
            using var fileLock = LockSaleMarker(marker);
            if (ReadPurchasePending(scope, marker) is not null)
                throw new InvalidOperationException("Resolve pending purchase before saving another.");
            if (lines.Count is < 1 or > 200) throw new ArgumentException("Add 1–200 purchase lines.");
            SaleSettlement.Calculate(total, cash, upi, cash, credit, confirmed);
            if (credit && (!scope.Modules.HasFlag(ShopModules.SupplierPayables) || supplier is null))
                throw new ArgumentException("Select a supplier and enable payables for credit purchase.");
            string key = Guid.NewGuid().ToString("N");
            using (var file = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(System.Text.Encoding.ASCII.GetBytes(key));
                file.Flush(true);
            }
            if (!licenceValid()) throw new UnauthorizedAccessException("A valid licence is required.");
            var receipt = IncomingStockWriter.PostPurchase(path, scope, key, lines, total, supplier, reference,
                cash, upi, confirmed, credit);
            lastAccess = System.Diagnostics.Stopwatch.GetTimestamp();
            return new(key, receipt);
        }
    }

    internal bool AcknowledgePendingPurchase(OwnerBusinessPreview expected, PendingPurchase pending)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Purchase);
            string marker = PurchaseMarker(scope);
            using var fileLock = LockSaleMarker(marker);
            if (ReadPurchasePending(scope, marker) != pending)
                throw new InvalidOperationException("Pending purchase changed; resolve again.");
            File.Delete(marker);
            return true;
        }
    }

    internal IReadOnlyList<InvoiceListRow> ReadPurchaseHistory(OwnerBusinessPreview expected)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Purchase);
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: true);
            RequireInvoiceScope(db, tx, scope);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT Id,Series,Number,BusinessDate,COALESCE(PartyNameSnapshot,''),TotalPaise
                FROM Documents WHERE BusinessId=$b AND LocationId=$l AND Type='PurchaseInvoice' AND State='Posted'
                ORDER BY Id DESC LIMIT 50;
                """;
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$l", scope.LocationId);
            using var row = cmd.ExecuteReader();
            var rows = new List<InvoiceListRow>();
            while (row.Read())
                rows.Add(new(row.GetInt64(0), row.GetString(1) + "-" + row.GetInt64(2), row.GetString(3), row.GetString(4), row.GetInt64(5)));
            return rows.AsReadOnly();
        }
    }
}
