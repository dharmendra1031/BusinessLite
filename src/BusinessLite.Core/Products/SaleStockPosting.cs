using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Products;

internal sealed class SaleStockBalance(long productId, long epoch, long ticks, long? value, long revision)
{
    internal long ProductId { get; } = productId;
    internal long Epoch { get; } = epoch;
    internal long Ticks { get; set; } = ticks;
    internal long? Value { get; set; } = value;
    internal long Revision { get; set; } = revision;

    internal long? AllocateCost(long quantity)
    {
        if (quantity <= 0 || quantity > Ticks)
            throw new InvalidOperationException("Insufficient stock.");
        if (Value is not long amount) return null;
        if (quantity == Ticks) return amount;
        Int128 numerator = (Int128)amount * quantity;
        Int128 rounded = (numerator + Ticks / 2) / Ticks;
        return (long)rounded;
    }
}

// The caller owns the immediate transaction; stock and invoice must commit together.
internal static class SaleStockPosting
{
    internal static Dictionary<long, SaleStockBalance> Prepare(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, IReadOnlyList<PosPreviewLine> lines)
    {
        var result = new Dictionary<long, SaleStockBalance>();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$l", scope.LocationId);
        var product = cmd.Parameters.AddWithValue("$p", 0L);
        foreach (var group in lines.GroupBy(l => l.Match.ProductId))
        {
            product.Value = group.Key;
            cmd.CommandText = "SELECT TrackStock FROM BusinessProducts WHERE BusinessId=$b AND Id=$p AND Active=1;";
            bool tracked = Convert.ToInt64(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Product unavailable.")) == 1;
            if (!tracked) continue;
            if (!scope.Modules.HasFlag(ShopModules.Inventory))
                throw new InvalidOperationException("Tracked product requires inventory to be enabled.");
            long required = group.Sum(l => l.BaseTicks);
            cmd.CommandText = """
                SELECT Epoch,BaseTicks,ValuePaise,Revision FROM StockBalances
                WHERE BusinessId=$b AND LocationId=$l AND BusinessProductId=$p LIMIT 2;
                """;
            using var reader = cmd.ExecuteReader();
            if (!reader.Read())
                throw new InvalidOperationException("Insufficient stock: " + group.First().Match.ProductName);
            var balance = new SaleStockBalance(group.Key, reader.GetInt64(0), reader.GetInt64(1),
                reader.IsDBNull(2) ? null : reader.GetInt64(2), reader.GetInt64(3));
            if (reader.Read())
                throw new InvalidOperationException("Multiple stock epochs require reconciliation before sale.");
            if (required > balance.Ticks)
                throw new InvalidOperationException("Insufficient stock: " + group.First().Match.ProductName);
            result.Add(group.Key, balance);
        }
        return result;
    }

    internal static void Deduct(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope,
        SaleStockBalance balance, long sourceLineId, long quantity, long? cost, string utc, string leg = "Sale")
    {
        if (quantity <= 0 || quantity > balance.Ticks || cost != balance.AllocateCost(quantity))
            throw new InvalidOperationException("Stock quantity or valuation changed.");
        long remaining = balance.Ticks - quantity;
        long? remainingValue = remaining == 0 ? 0L :
            balance.Value.HasValue && cost.HasValue ? balance.Value.Value - cost.Value : null;
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE StockBalances SET BaseTicks=$remaining,ValuePaise=$value,Revision=Revision+1
            WHERE BusinessId=$b AND LocationId=$l AND BusinessProductId=$p AND Epoch=$epoch
                AND Revision=$revision AND BaseTicks=$before AND ValuePaise IS $oldValue;
            """;
        cmd.Parameters.AddWithValue("$remaining", remaining);
        cmd.Parameters.AddWithValue("$value", (object?)remainingValue ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$l", scope.LocationId);
        cmd.Parameters.AddWithValue("$p", balance.ProductId);
        cmd.Parameters.AddWithValue("$epoch", balance.Epoch);
        cmd.Parameters.AddWithValue("$revision", balance.Revision);
        cmd.Parameters.AddWithValue("$before", balance.Ticks);
        cmd.Parameters.AddWithValue("$oldValue", (object?)balance.Value ?? DBNull.Value);
        if (cmd.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("Stock changed; retry the same sale.");
        cmd.Parameters.Clear();
        cmd.CommandText = """
            INSERT INTO StockMovements(BusinessId,LocationId,BusinessProductId,SourceLineId,Leg,Epoch,
                DeltaBaseTicks,DeltaValuePaise,ResultBaseTicks,CreatedUtc,ActorUserId)
            VALUES($b,$l,$p,$line,$leg,$epoch,$delta,$cost,$remaining,$utc,$actor);
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$l", scope.LocationId);
        cmd.Parameters.AddWithValue("$p", balance.ProductId);
        cmd.Parameters.AddWithValue("$line", sourceLineId);
        cmd.Parameters.AddWithValue("$leg", leg);
        cmd.Parameters.AddWithValue("$epoch", balance.Epoch);
        cmd.Parameters.AddWithValue("$delta", -quantity);
        cmd.Parameters.AddWithValue("$cost", (object?)(-cost) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$remaining", remaining);
        cmd.Parameters.AddWithValue("$utc", utc);
        cmd.Parameters.AddWithValue("$actor", scope.OwnerId);
        cmd.ExecuteNonQuery();
        balance.Ticks = remaining;
        balance.Value = remainingValue;
        balance.Revision++;
    }
}
