using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using BusinessLite.Core.Database;
using BusinessLite.Core.Products;

namespace BusinessLite.Core.Setup;

internal sealed record PendingAdjustment(string Key, SaleReceipt? Receipt);

public sealed partial class OwnerPreviewSession
{
    private string AdjustmentMarker(OwnerBusinessPreview scope) =>
        path + $".pending-adjustment-{scope.InstallationId}-{scope.BusinessId}-{scope.LocationId}-{scope.OwnerId}";

    private PendingAdjustment? ReadAdjustmentPending(OwnerBusinessPreview scope, string marker)
    {
        var pending = ReadPending(scope, marker, "StockAdjustment");
        return pending is null ? null : new(pending.Key, pending.Receipt);
    }

    internal PendingAdjustment? ResolveAdjustment(OwnerBusinessPreview expected)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Inventory);
            string marker = AdjustmentMarker(scope);
            using var fileLock = LockSaleMarker(marker);
            return ReadAdjustmentPending(scope, marker);
        }
    }

    internal bool AcknowledgeAdjustment(OwnerBusinessPreview expected, PendingAdjustment pending)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Inventory);
            string marker = AdjustmentMarker(scope);
            using var fileLock = LockSaleMarker(marker);
            if (ReadAdjustmentPending(scope, marker) != pending)
                throw new InvalidOperationException("Adjustment outcome changed; review it again.");
            File.Delete(marker);
            return true;
        }
    }

    internal PendingAdjustment PostAdjustment(OwnerBusinessPreview expected, InventoryRow countedAgainst,
        long counted, string reason, long? unitCost)
    {
        reason = reason.Trim();
        if (reason.Length is < 3 or > 200 || counted < 0 || counted > QuantityConversion.MaximumQuantityTicks ||
            unitCost is < 0 or > 100_000_000_000 || countedAgainst.EpochCount != 1 ||
            countedAgainst.Ticks is not long before || countedAgainst.StockRevision is null ||
            countedAgainst.Epoch is null || before == counted || (counted < before && unitCost.HasValue))
            throw new ArgumentException("Enter a changed physical count and reason. Cost applies only to added stock.");
        lock (gate)
        {
            var scope = OperationalScope(expected, ShopModules.Inventory);
            string marker = AdjustmentMarker(scope);
            using var fileLock = LockSaleMarker(marker);
            if (ReadAdjustmentPending(scope, marker) is not null)
                throw new InvalidOperationException("Review pending stock adjustment before saving again.");
            string key = Guid.NewGuid().ToString("N");
            // Acquire the SQLite writer reservation before checking the count snapshot.
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: false);
            var current = BusinessLite.Core.Security.OwnerScopeRepository.ReadScopes(db, tx, ownerId, scope.BusinessId,
                scope.LocationId, installationId, securityRevision).SingleOrDefault()
                ?? throw new UnauthorizedAccessException("Inventory access denied.");
            if (current.SettingsRevision != scope.SettingsRevision || !current.Modules.HasFlag(ShopModules.Inventory)
                || !current.InstallationSetupComplete || !current.BusinessSetupComplete || !licenceValid())
                throw new UnauthorizedAccessException("Inventory access changed.");
            var product = ProductRepository.ReadPosPreview(db, tx, current, countedAgainst.Id);
            var unit = product.Units.Single(u => u.IsBase);
            if (product.Revision != countedAgainst.Revision || unit.Id != countedAgainst.UnitId ||
                unit.TicksPerUnit != countedAgainst.Scale)
                throw new InvalidOperationException("Product changed; refresh stock and recount.");
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            void Set(string sql, params (string Name, object? Value)[] parameters)
            {
                cmd.Parameters.Clear();
                cmd.CommandText = sql;
                foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
            }
            Set("SELECT TrackStock FROM BusinessProducts WHERE BusinessId=$b AND Id=$p AND Active=1;",
                ("$b", scope.BusinessId), ("$p", product.Id));
            if (Convert.ToInt64(cmd.ExecuteScalar()) != 1)
                throw new InvalidOperationException("Product is not stock tracked.");
            Set("""
                SELECT Epoch,BaseTicks,ValuePaise,Revision FROM StockBalances
                WHERE BusinessId=$b AND LocationId=$l AND BusinessProductId=$p LIMIT 2;
                """, ("$b", scope.BusinessId), ("$l", scope.LocationId), ("$p", product.Id));
            SaleStockBalance balance;
            using (var row = cmd.ExecuteReader())
            {
                if (!row.Read()) throw new InvalidOperationException("Record opening stock first.");
                balance = new(product.Id, row.GetInt64(0), row.GetInt64(1),
                    row.IsDBNull(2) ? null : row.GetInt64(2), row.GetInt64(3));
                if (row.Read() || balance.Epoch != countedAgainst.Epoch || balance.Revision != countedAgainst.StockRevision
                    || balance.Ticks != before || balance.Value != countedAgainst.ValuePaise)
                    throw new InvalidOperationException("Stock changed since counting; refresh and recount.");
            }
            long delta = counted - before, amount = Math.Abs(delta);
            long? cost;
            if (delta < 0) cost = balance.AllocateCost(amount);
            else if (unitCost is long rate)
                cost = rate == 0 ? 0 : QuantityConversion.CalculateGross(amount, unit.TicksPerUnit, rate);
            else if (before > 0 && balance.Value is long value)
            {
                Int128 numerator = (Int128)value * amount;
                Int128 rounded = (numerator + before / 2) / before;
                if (rounded > QuantityConversion.MaximumLinePaise)
                    throw new ArgumentException("Stock value exceeds supported limits.");
                cost = (long)rounded;
            }
            else cost = null;
            if (delta > 0 && balance.Value.HasValue && cost.HasValue &&
                balance.Value.Value + cost.Value > QuantityConversion.MaximumLinePaise)
                throw new ArgumentException("Stock value exceeds supported limits.");
            Set("SELECT TimeZoneId FROM Businesses WHERE Id=$b;", ("$b", scope.BusinessId));
            var zone = (string)(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Business timezone unavailable."));
            var now = DateTime.UtcNow;
            string utc = now.ToString("O", CultureInfo.InvariantCulture);
            string date = BusinessDate.FromUtc(now, zone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                scope.BusinessId,
                scope.LocationId,
                scope.OwnerId,
                scope.SettingsRevision,
                Product = product.Id,
                countedAgainst.Revision,
                countedAgainst.Epoch,
                countedAgainst.StockRevision,
                Before = before,
                Counted = counted,
                Reason = reason,
                UnitCost = unitCost
            })));
            using (var file = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(System.Text.Encoding.ASCII.GetBytes(key));
                file.Flush(true);
            }
            Set("""
                INSERT INTO NumberSequences(BusinessId,Type,Series,NextNumber) VALUES($b,'StockAdjustment','A',1)
                ON CONFLICT(BusinessId,Type,Series) DO NOTHING;
                """, ("$b", scope.BusinessId));
            cmd.ExecuteNonQuery();
            Set("""
                UPDATE NumberSequences SET NextNumber=NextNumber+1
                WHERE BusinessId=$b AND Type='StockAdjustment' AND Series='A' AND NextNumber<1000000000000
                RETURNING NextNumber-1;
                """, ("$b", scope.BusinessId));
            long number = Convert.ToInt64(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Adjustment sequence unavailable."));
            Set("""
                INSERT INTO Documents(BusinessId,LocationId,Type,State,Series,Currency,BusinessDate,CreatedUtc,
                    ActorUserId,SubtotalPaise,DiscountPaise,TotalPaise,InventoryTracked)
                VALUES($b,$l,'StockAdjustment','Draft','A',$currency,$date,$utc,$actor,0,0,0,1) RETURNING Id;
                """, ("$b", scope.BusinessId), ("$l", scope.LocationId), ("$currency", scope.Currency),
                ("$date", date), ("$utc", utc), ("$actor", scope.OwnerId));
            long id = Convert.ToInt64(cmd.ExecuteScalar());
            Set("""
                INSERT INTO DocumentLines(BusinessId,DocumentId,LineNo,BusinessProductId,ProductUnitId,ProductNameSnapshot,
                    UnitCodeSnapshot,QuantityTicks,BaseQuantityTicks,ConversionNumerator,ConversionDenominator,
                    RatePaise,GrossPaise,DiscountPaise,NetPaise,CostPaise,StockApplicable)
                VALUES($b,$doc,1,$p,$u,$name,$code,$qty,$qty,1,1,$rate,0,0,0,$cost,1) RETURNING Id;
                """, ("$b", scope.BusinessId), ("$doc", id), ("$p", product.Id), ("$u", unit.Id),
                ("$name", product.Name), ("$code", unit.UnitCode), ("$qty", amount), ("$rate", unitCost ?? 0), ("$cost", cost));
            long lineId = Convert.ToInt64(cmd.ExecuteScalar());
            if (delta > 0) IncomingStockPosting.Add(db, tx, current, balance, lineId, amount, cost, "Adjustment", utc);
            else SaleStockPosting.Deduct(db, tx, current, balance, lineId, amount, cost, utc, "Adjustment");
            Set("""
                UPDATE Documents SET State='Posted',Number=$number,PostedUtc=$utc,RequestKey=$key,RequestHash=$hash
                WHERE BusinessId=$b AND Id=$doc AND State='Draft';
                """, ("$b", scope.BusinessId), ("$doc", id), ("$number", number), ("$utc", utc), ("$key", key), ("$hash", hash));
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Adjustment posting failed.");
            Set("""
                INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
                VALUES($b,$actor,'PostAdjustment',$target,$utc,$reason);
                """, ("$b", scope.BusinessId), ("$actor", scope.OwnerId),
                ("$target", "StockAdjustment:" + id), ("$utc", utc), ("$reason", reason));
            cmd.ExecuteNonQuery();
            tx.Commit();
            lastAccess = System.Diagnostics.Stopwatch.GetTimestamp();
            return new(key, new SaleReceipt(id, "A", number, 0));
        }
    }
}
