using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Products;

// Stock conversion must be exact regardless of price source.
// Derived prices are calculated for the entire line, never from a rounded pack price.
public static class UnitSellingPrice
{
    public static long? CalculateGross(StagedProductUnit unit, long quantityTicks,
        int baseTicksPerUnit, long? baseSellingPricePaise)
    {
        ArgumentNullException.ThrowIfNull(unit);
        long baseTicks = QuantityConversion.ToBaseTicks(quantityTicks, unit.TicksPerUnit,
            baseTicksPerUnit, unit.Numerator, unit.Denominator);
        if (!unit.IsBase && unit.SellingPriceOverridePaise is long selectedPrice)
            return QuantityConversion.CalculateGross(quantityTicks, unit.TicksPerUnit, selectedPrice);
        return baseSellingPricePaise is long basePrice
            ? QuantityConversion.CalculateGross(baseTicks, baseTicksPerUnit, basePrice)
            : null;
    }
}

internal static partial class ProductRepository
{
    internal static long UpdateUnitPrice(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope,
        long listingId, long expectedRevision, long unitId, long? price)
    {
        var unit = ReadUnits(db, tx, scope, listingId).SingleOrDefault(row => row.Id == unitId)
            ?? throw new ArgumentException("Select an active unit of this product.");
        // Base price has one authoritative storage location.
        if (unit.IsBase)
            return UpdatePrice(db, tx, scope, listingId, expectedRevision, price);

        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE BusinessProducts SET Revision=Revision+1
            WHERE BusinessId=$b AND Id=$p AND Active=1 AND Revision=$revision
            RETURNING Revision;
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$p", listingId);
        cmd.Parameters.AddWithValue("$revision", expectedRevision);
        object? revision = cmd.ExecuteScalar();
        if (revision is null) throw new InvalidOperationException("Product unavailable or changed; reload.");

        cmd.Parameters.Clear();
        cmd.CommandText = """
            UPDATE ProductUnits SET SellingPricePaise=$price
            WHERE BusinessId=$b AND BusinessProductId=$p AND Id=$unit AND Active=1 AND IsBase=0;
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$p", listingId);
        cmd.Parameters.AddWithValue("$unit", unitId);
        cmd.Parameters.AddWithValue("$price", (object?)price ?? DBNull.Value);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Unit unavailable.");
        WriteCatalogueAudit(db, tx, scope, "StageUnitPrice", listingId);
        return Convert.ToInt64(revision);
    }
}
