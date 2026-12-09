using BusinessLite.Core.Database;
using BusinessLite.Core.Products;

namespace BusinessLite.Core.Setup;

internal sealed record InventoryRow(long Id, string Name, long Revision, long UnitId, string Unit,
    int Scale, long EpochCount, long? Ticks, long? ValuePaise, long? Epoch, long? StockRevision);
internal sealed record InventoryMovement(string Date, string Number, string Kind, decimal Change, decimal Balance, string Reason);
internal sealed record PendingOpening(string Key, SaleReceipt? Receipt);

public sealed partial class OwnerPreviewSession
{
    internal IReadOnlyList<InventoryRow> ReadInventory(OwnerBusinessPreview expected, string search, long afterId = 0)
    {
        if (search.Length > 100 || afterId < 0) throw new ArgumentException("Invalid stock search.");
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Inventory);
            return ExecuteCatalogueTransaction(scope.BusinessId, scope.LocationId, scope.SettingsRevision, false,
                (db, tx, current) =>
                {
                    using var cmd = db.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = """
                        SELECT bp.Id,bp.DisplayName,bp.Revision,pu.Id,u.Code,u.TicksPerUnit,
                            COUNT(sb.Epoch),CASE WHEN COUNT(sb.Epoch)=1 THEN MAX(sb.BaseTicks) END,
                            CASE WHEN COUNT(sb.Epoch)=1 THEN MAX(sb.ValuePaise) END,
                            CASE WHEN COUNT(sb.Epoch)=1 THEN MAX(sb.Epoch) END,
                            CASE WHEN COUNT(sb.Epoch)=1 THEN MAX(sb.Revision) END
                        FROM BusinessProducts bp
                        JOIN ProductUnits pu ON pu.BusinessId=bp.BusinessId AND pu.BusinessProductId=bp.Id AND pu.IsBase=1
                        JOIN Units u ON u.Id=pu.UnitId
                        LEFT JOIN StockBalances sb ON sb.BusinessId=bp.BusinessId AND sb.LocationId=$l AND sb.BusinessProductId=bp.Id
                        WHERE bp.BusinessId=$b AND bp.Active=1 AND bp.TrackStock=1 AND bp.Id>$after
                            AND (bp.DisplayName LIKE $q ESCAPE '!' OR bp.SkuKey LIKE $q ESCAPE '!')
                        GROUP BY bp.Id,bp.DisplayName,bp.Revision,pu.Id,u.Code,u.TicksPerUnit
                        ORDER BY bp.Id LIMIT 51;
                        """;
                    cmd.Parameters.AddWithValue("$b", current.BusinessId);
                    cmd.Parameters.AddWithValue("$l", current.LocationId);
                    cmd.Parameters.AddWithValue("$after", afterId);
                    cmd.Parameters.AddWithValue("$q", "%" + search.Trim().Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%");
                    using var row = cmd.ExecuteReader();
                    var result = new List<InventoryRow>();
                    while (row.Read())
                        result.Add(new(row.GetInt64(0), row.GetString(1), row.GetInt64(2), row.GetInt64(3),
                            row.GetString(4), row.GetInt32(5), row.GetInt64(6),
                            row.IsDBNull(7) ? null : row.GetInt64(7), row.IsDBNull(8) ? null : row.GetInt64(8),
                            row.IsDBNull(9) ? null : row.GetInt64(9), row.IsDBNull(10) ? null : row.GetInt64(10)));
                    return (IReadOnlyList<InventoryRow>)result.AsReadOnly();
                });
        }
    }

    internal IReadOnlyList<InventoryMovement> ReadInventoryMovements(OwnerBusinessPreview expected, long id)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Inventory);
            return ExecuteCatalogueTransaction(scope.BusinessId, scope.LocationId, scope.SettingsRevision, false,
                (db, tx, current) =>
                {
                    using var cmd = db.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = """
                        SELECT d.BusinessDate,d.Series,d.Number,m.Leg,m.DeltaBaseTicks,m.ResultBaseTicks,u.TicksPerUnit,
                            COALESCE((SELECT a.Summary FROM AuditEvents a WHERE a.BusinessId=m.BusinessId
                                AND a.Action='PostAdjustment' AND a.Target='StockAdjustment:'||d.Id ORDER BY a.Id DESC LIMIT 1),'')
                        FROM StockMovements m JOIN DocumentLines dl ON dl.BusinessId=m.BusinessId AND dl.Id=m.SourceLineId
                        JOIN Documents d ON d.BusinessId=dl.BusinessId AND d.Id=dl.DocumentId AND d.State='Posted'
                        JOIN ProductUnits pu ON pu.BusinessId=m.BusinessId AND pu.BusinessProductId=m.BusinessProductId AND pu.IsBase=1
                        JOIN Units u ON u.Id=pu.UnitId
                        WHERE m.BusinessId=$b AND m.LocationId=$l AND m.BusinessProductId=$p
                        ORDER BY m.Id DESC LIMIT 50;
                        """;
                    cmd.Parameters.AddWithValue("$b", current.BusinessId);
                    cmd.Parameters.AddWithValue("$l", current.LocationId);
                    cmd.Parameters.AddWithValue("$p", id);
                    using var row = cmd.ExecuteReader();
                    var result = new List<InventoryMovement>();
                    while (row.Read())
                        result.Add(new(row.GetString(0), row.GetString(1) + "-" + row.GetInt64(2), row.GetString(3),
                            (decimal)row.GetInt64(4) / row.GetInt32(6), (decimal)row.GetInt64(5) / row.GetInt32(6), row.GetString(7)));
                    return (IReadOnlyList<InventoryMovement>)result.AsReadOnly();
                });
        }
    }

    private string OpeningMarker(OwnerBusinessPreview scope) =>
        path + $".pending-opening-{scope.InstallationId}-{scope.BusinessId}-{scope.LocationId}-{scope.OwnerId}";

    private PendingOpening? ReadOpeningPending(OwnerBusinessPreview scope, string marker)
    {
        var pending = ReadPending(scope, marker, "StockOpening");
        return pending is null ? null : new(pending.Key, pending.Receipt);
    }

    internal PendingOpening? ResolveOpening(OwnerBusinessPreview expected)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Inventory);
            string marker = OpeningMarker(scope);
            using var fileLock = LockSaleMarker(marker);
            return ReadOpeningPending(scope, marker);
        }
    }

    internal PendingOpening PostOpening(OwnerBusinessPreview expected, ReceiptInput line)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Inventory);
            string marker = OpeningMarker(scope);
            using var fileLock = LockSaleMarker(marker);
            if (ReadOpeningPending(scope, marker) is not null)
                throw new InvalidOperationException("Review pending opening stock before saving again.");
            if (line.QuantityTicks <= 0 || line.QuantityTicks > QuantityConversion.MaximumQuantityTicks ||
                line.UnitCostPaise is < 0 or > 100_000_000_000)
                throw new ArgumentException("Enter a positive quantity and valid unit cost.");
            string key = Guid.NewGuid().ToString("N");
            using (var file = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(System.Text.Encoding.ASCII.GetBytes(key));
                file.Flush(true);
            }
            if (!licenceValid()) throw new UnauthorizedAccessException("A valid licence is required.");
            var receipt = IncomingStockWriter.PostOpening(path, scope, key, [line]);
            lastAccess = System.Diagnostics.Stopwatch.GetTimestamp();
            return new(key, new SaleReceipt(receipt.Id, receipt.Series, receipt.Number, receipt.TotalPaise));
        }
    }

    internal bool AcknowledgeOpening(OwnerBusinessPreview expected, PendingOpening pending)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Inventory);
            string marker = OpeningMarker(scope);
            using var fileLock = LockSaleMarker(marker);
            if (ReadOpeningPending(scope, marker) != pending)
                throw new InvalidOperationException("Opening stock outcome changed; review it again.");
            File.Delete(marker);
            return true;
        }
    }
}
