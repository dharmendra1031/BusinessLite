using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Products;

public sealed record PosPreviewProduct(long Id, string Name, long Revision, long? BasePrice,
    IReadOnlyList<StagedProductUnit> Units)
{
    public StagedBarcodeMatch Select(long unitId)
    {
        var unit = Units.Single(u => u.Id == unitId);
        return new(Id, Name, "", unit, Revision, BasePrice, Units.Single(u => u.IsBase).TicksPerUnit);
    }
}

public sealed record PosPreviewLine(StagedBarcodeMatch Match, long QuantityTicks, long BaseTicks, long GrossPaise);

public sealed record PosSettlement(long CashPaise, long UpiPaise, long TenderPaise, long ChangePaise);

// In-memory preview only: no stock, money, invoice or durable state is posted.
public sealed class PosPreviewCart
{
    private readonly List<PosPreviewLine> lines = [];
    public IReadOnlyList<PosPreviewLine> Lines => lines.AsReadOnly();
    public long TotalPaise => lines.Sum(l => l.GrossPaise);

    public void Add(StagedBarcodeMatch match, long ticks)
    {
        ArgumentNullException.ThrowIfNull(match);
        if (lines.Any(l => l.Match.ProductId == match.ProductId && l.Match.ProductRevision != match.ProductRevision))
            throw new InvalidOperationException("Product changed. Remove its old cart lines and select it again.");
        int index = lines.FindIndex(l => l.Match.ProductId == match.ProductId && l.Match.Unit.Id == match.Unit.Id);
        long combined = checked(ticks + (index < 0 ? 0 : lines[index].QuantityTicks));
        if (ticks < 1) throw new ArgumentOutOfRangeException(nameof(ticks));
        long gross = match.QuoteGross(combined) ?? throw new ArgumentException("Set a selling price before billing.");
        long baseTicks = QuantityConversion.ToBaseTicks(combined, match.Unit.TicksPerUnit,
            match.BaseTicksPerUnit, match.Unit.Numerator, match.Unit.Denominator);
        long total = checked(TotalPaise - (index < 0 ? 0 : lines[index].GrossPaise) + gross);
        if (total > QuantityConversion.MaximumLinePaise || (index < 0 && lines.Count >= 200))
            throw new ArgumentException("Cart exceeds supported limits.");
        var line = new PosPreviewLine(match, combined, baseTicks, gross);
        if (index < 0) lines.Add(line);
        else lines[index] = line;
    }

    public void RemoveAt(int index) => lines.RemoveAt(index);
    public void Clear() => lines.Clear();

    public PosSettlement PreviewSettlement(long cash, long upi, long tender)
    {
        if (TotalPaise <= 0 || cash < 0 || upi < 0 || cash > TotalPaise || upi != TotalPaise - cash ||
            tender < cash || tender > QuantityConversion.MaximumLinePaise || (cash == 0 && tender != 0))
            throw new ArgumentException("Cash and UPI must cover the bill exactly; cash tender must cover the cash portion.");
        return new(cash, upi, tender, tender - cash);
    }
}

internal static partial class ProductRepository
{
    internal static PosPreviewProduct ReadPosPreview(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, long listingId)
    {
        var units = ReadUnits(db, tx, scope, listingId);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT DisplayName,Revision,SellingPricePaise FROM BusinessProducts
            WHERE BusinessId=$b AND Id=$p AND Active=1;
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        cmd.Parameters.AddWithValue("$p", listingId);
        using var row = cmd.ExecuteReader();
        if (!row.Read()) throw new InvalidOperationException("Product unavailable.");
        return new(listingId, row.GetString(0), row.GetInt64(1),
            row.IsDBNull(2) ? null : row.GetInt64(2), units);
    }
}
