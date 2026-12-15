using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Products;

public sealed record StagedBarcodeMatch(long ProductId, string ProductName, string Barcode,
    StagedProductUnit Unit, long ProductRevision, long? BaseSellingPricePaise = null, int BaseTicksPerUnit = 1, string? BaseUnitCode = null)
{
    public string UnitLabel => Unit.Label(BaseUnitCode);
    public long? QuoteGross(long quantityTicks) => UnitSellingPrice.CalculateGross(
        Unit, quantityTicks, BaseTicksPerUnit, BaseSellingPricePaise);
}

public sealed record StagedUnitBarcode(string Code, long ProductUnitId);

internal static partial class ProductRepository
{
    internal static long AddUnitBarcode(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, long listingId, long expectedRevision, long unitId, string code)
    {
        if (!ReadUnits(db, tx, scope, listingId).Any(unit => unit.Id == unitId))
            throw new ArgumentException("Select an active unit of this product.");

        CheckCodeAvailability(db, tx, scope.BusinessId, null, code);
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
            INSERT INTO ProductCodes(BusinessId,BusinessProductId,ProductUnitId,CodeKey)
            VALUES($b,$p,$unit,$code);
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$p", listingId);
        cmd.Parameters.AddWithValue("$unit", unitId);
        cmd.Parameters.AddWithValue("$code", code);
        cmd.ExecuteNonQuery();
        WriteCatalogueAudit(db, tx, scope, "StageUnitBarcode", listingId);
        return Convert.ToInt64(revision);
    }

    internal static IReadOnlyList<StagedUnitBarcode> ReadUnitBarcodes(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, long listingId)
    {
        var active = ReadUnits(db, tx, scope, listingId);
        long baseId = active.Single(u => u.IsBase).Id;
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT CodeKey,COALESCE(ProductUnitId,$base)
            FROM ProductCodes WHERE BusinessId=$b AND BusinessProductId=$p ORDER BY CodeKey;
            """;
        cmd.Parameters.AddWithValue("$base", baseId);
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$p", listingId);
        var codes = new List<StagedUnitBarcode>();
        using var row = cmd.ExecuteReader();
        while (row.Read())
            codes.Add(new StagedUnitBarcode(row.GetString(0), row.GetInt64(1)));
        return codes.AsReadOnly();
    }

    // Staging only: removal permits correcting an accidental attachment before any posting.
    internal static long RemoveUnitBarcode(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, long listingId, long expectedRevision, long unitId, string code)
    {
        var unit = ReadUnits(db, tx, scope, listingId).SingleOrDefault(u => u.Id == unitId)
            ?? throw new ArgumentException("Select an active unit of this product.");
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE BusinessProducts SET Revision=Revision+1
            WHERE BusinessId=$b AND Id=$p AND Active=1 AND Revision=$revision RETURNING Revision;
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$p", listingId);
        cmd.Parameters.AddWithValue("$revision", expectedRevision);
        object? revision = cmd.ExecuteScalar();
        if (revision is null) throw new InvalidOperationException("Product unavailable or changed; reload.");
        cmd.Parameters.Clear();
        cmd.CommandText = """
            DELETE FROM ProductCodes WHERE BusinessId=$b AND BusinessProductId=$p AND CodeKey=$code
                AND (ProductUnitId=$unit OR (ProductUnitId IS NULL AND $isBase=1));
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$p", listingId);
        cmd.Parameters.AddWithValue("$unit", unitId);
        cmd.Parameters.AddWithValue("$code", code);
        cmd.Parameters.AddWithValue("$isBase", unit.IsBase ? 1 : 0);
        if (cmd.ExecuteNonQuery() != 1) throw new ArgumentException("Barcode is not attached to this unit.");
        WriteCatalogueAudit(db, tx, scope, "RemoveStagedUnitBarcode", listingId);
        return Convert.ToInt64(revision);
    }

    internal static StagedBarcodeMatch? ResolveBarcode(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, string code)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT bp.Id,bp.DisplayName,pc.CodeKey,u.Code,pu.Numerator,pu.Denominator,
                pu.IsBase,u.TicksPerUnit,pu.Id,bp.Revision,
                CASE WHEN pu.IsBase=0 THEN pu.SellingPricePaise ELSE NULL END,
                bp.SellingPricePaise,bu.TicksPerUnit,bu.Code
            FROM ProductCodes pc
            JOIN BusinessProducts bp ON bp.BusinessId=pc.BusinessId AND bp.Id=pc.BusinessProductId
            JOIN Products p ON p.Id=bp.ProductId
            JOIN Units bu ON bu.Id=p.BaseUnitId AND bu.Active=1
            JOIN ProductUnits pu ON pu.BusinessId=pc.BusinessId AND pu.BusinessProductId=pc.BusinessProductId
                AND (pu.Id=pc.ProductUnitId OR (pc.ProductUnitId IS NULL AND pu.IsBase=1))
            JOIN Units u ON u.Id=pu.UnitId
            WHERE pc.BusinessId=$b AND pc.CodeKey=$code
                AND bp.Active=1 AND p.Active=1 AND pu.Active=1 AND u.Active=1;
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$code", code);
        using var row = cmd.ExecuteReader();
        if (!row.Read()) return null;
        return new StagedBarcodeMatch(row.GetInt64(0), row.GetString(1), row.GetString(2),
            new StagedProductUnit(row.GetString(3), row.GetInt64(4), row.GetInt64(5),
                row.GetInt64(6) == 1, row.GetInt32(7), row.GetInt64(8),
                row.IsDBNull(10) ? null : row.GetInt64(10)), row.GetInt64(9),
            row.IsDBNull(11) ? null : row.GetInt64(11), row.GetInt32(12), row.GetString(13));
    }
}
