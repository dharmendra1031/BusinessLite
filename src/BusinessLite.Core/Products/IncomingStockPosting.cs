using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Products;

internal static class IncomingStockPosting
{
    internal static SaleStockBalance Load(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, long productId, bool opening)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT Epoch,BaseTicks,ValuePaise,Revision FROM StockBalances
            WHERE BusinessId=$b AND LocationId=$l AND BusinessProductId=$p LIMIT 2;
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$l", scope.LocationId);
        cmd.Parameters.AddWithValue("$p", productId);
        using (var row = cmd.ExecuteReader())
        {
            if (row.Read())
            {
                if (opening) throw new InvalidOperationException("Opening stock already exists; use adjustment.");
                var result = new SaleStockBalance(productId, row.GetInt64(0), row.GetInt64(1),
                    row.IsDBNull(2) ? null : row.GetInt64(2), row.GetInt64(3));
                if (row.Read()) throw new InvalidOperationException("Stock epochs require reconciliation.");
                return result;
            }
        }
        cmd.CommandText = """
            INSERT INTO StockBalances(BusinessId,LocationId,BusinessProductId,Epoch,BaseTicks,ValuePaise)
            VALUES($b,$l,$p,1,0,0);
            """;
        cmd.ExecuteNonQuery();
        return new(productId, 1, 0, 0, 0);
    }

    internal static void Add(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope,
        SaleStockBalance balance, long sourceLine, long ticks, long? cost, string leg, string utc)
    {
        long after = checked(balance.Ticks + ticks);
        long? oldValue = balance.Ticks == 0 ? 0L : balance.Value;
        long? value = oldValue.HasValue && cost.HasValue ? checked(oldValue.Value + cost.Value) : null;
        if (ticks <= 0 || after > QuantityConversion.MaximumQuantityTicks ||
            cost is < 0 || value > QuantityConversion.MaximumLinePaise)
            throw new ArgumentException("Stock quantity or value exceeds supported limits.");
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        void Set(string sql, params (string Name, object? Value)[] args)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = sql;
            foreach (var (name, item) in args)
                cmd.Parameters.AddWithValue(name, item ?? DBNull.Value);
        }
        Set("""
            UPDATE StockBalances SET BaseTicks=$after,ValuePaise=$value,Revision=Revision+1
            WHERE BusinessId=$b AND LocationId=$l AND BusinessProductId=$p AND Epoch=$epoch
                AND Revision=$revision AND BaseTicks=$before AND ValuePaise IS $old;
            """, ("$after", after), ("$value", value), ("$b", scope.BusinessId), ("$l", scope.LocationId),
            ("$p", balance.ProductId), ("$epoch", balance.Epoch), ("$revision", balance.Revision),
            ("$before", balance.Ticks), ("$old", balance.Value));
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Stock changed; retry the same request.");
        Set("""
            INSERT INTO StockMovements(BusinessId,LocationId,BusinessProductId,SourceLineId,Leg,Epoch,
                DeltaBaseTicks,DeltaValuePaise,ResultBaseTicks,CreatedUtc,ActorUserId)
            VALUES($b,$l,$p,$line,$leg,$epoch,$qty,$cost,$after,$utc,$actor);
            """, ("$b", scope.BusinessId), ("$l", scope.LocationId), ("$p", balance.ProductId),
            ("$line", sourceLine), ("$leg", leg), ("$epoch", balance.Epoch), ("$qty", ticks),
            ("$cost", cost), ("$after", after), ("$utc", utc), ("$actor", scope.OwnerId));
        cmd.ExecuteNonQuery();
        balance.Ticks = after;
        balance.Value = value;
        balance.Revision++;
    }
}
