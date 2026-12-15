using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Products;

public sealed record PosPreviewProduct(long Id, string Name, long Revision, long? BasePrice,
    IReadOnlyList<StagedProductUnit> Units)
{
    public StagedBarcodeMatch Select(long unitId)
    {
        var unit = Units.Single(u => u.Id == unitId);
        var baseUnit = Units.Single(u => u.IsBase);
        return new(Id, Name, "", unit, Revision, BasePrice, baseUnit.TicksPerUnit, baseUnit.UnitCode);
    }
}

public sealed record PosPreviewLine(StagedBarcodeMatch Match, long QuantityTicks, long BaseTicks, long GrossPaise);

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
        WriteQuantity(index, match, combined);
    }

    public void ChangeQuantity(int index, long ticks)
    {
        var old = lines[index];
        WriteQuantity(index, old.Match, ticks);
    }

    private void WriteQuantity(int index, StagedBarcodeMatch match, long ticks)
    {
        if (ticks is < 1 or > QuantityConversion.MaximumQuantityTicks)
            throw new ArgumentException("Enter a positive supported quantity.");
        long gross = match.QuoteGross(ticks) ?? throw new ArgumentException("Set a selling price before billing.");
        long baseTicks = QuantityConversion.ToBaseTicks(ticks, match.Unit.TicksPerUnit,
            match.BaseTicksPerUnit, match.Unit.Numerator, match.Unit.Denominator);
        long total = checked(TotalPaise - (index < 0 ? 0 : lines[index].GrossPaise) + gross);
        if (total > QuantityConversion.MaximumLinePaise || (index < 0 && lines.Count >= 200))
            throw new ArgumentException("Cart exceeds supported limits.");
        var line = new PosPreviewLine(match, ticks, baseTicks, gross);
        if (index < 0) lines.Add(line);
        else lines[index] = line;
    }

    public void RemoveAt(int index) => lines.RemoveAt(index);
    public void Clear() => lines.Clear();

    public PosSettlement PreviewSettlement(long cash, long upi, long tender, bool upiConfirmed)
    {
        if (lines.Count == 0) throw new ArgumentException("Add an item before checkout.");
        return SaleSettlement.Calculate(TotalPaise, cash, upi, tender, false, upiConfirmed);
    }
}

internal static partial class ProductRepository
{
    internal static PosSettlement ValidatePosPreviewCheckout(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, IReadOnlyList<PosPreviewLine> lines, long expectedTotal,
        long cash, long upi, long tender, bool upiConfirmed, bool credit = false, long exchangeCredit = 0, bool roundCash = false)
    {
        if (!scope.Modules.HasFlag(ShopModules.Billing))
            throw new InvalidOperationException("Billing is disabled for this business.");
        if (lines.Count is < 1 or > 200) throw new ArgumentException("Select 1–200 cart lines.");
        var products = new Dictionary<long, PosPreviewProduct>();
        var seen = new HashSet<(long Product, long Unit)>();
        long total = 0;
        foreach (var line in lines)
        {
            if (!seen.Add((line.Match.ProductId, line.Match.Unit.Id)))
                throw new ArgumentException("Merge identical product and unit lines before checkout.");
            if (!products.TryGetValue(line.Match.ProductId, out var product))
            {
                product = ReadPosPreview(db, tx, scope, line.Match.ProductId);
                products.Add(product.Id, product);
            }
            var active = product.Units.SingleOrDefault(u => u.Id == line.Match.Unit.Id);
            if (active is null || product.Revision != line.Match.ProductRevision)
                throw new ArgumentException("Product price or unit changed. Remove the old cart lines and select the product again.");
            var current = product.Select(active.Id);
            if (current.ProductName != line.Match.ProductName || current.Unit != line.Match.Unit ||
                current.BaseSellingPricePaise != line.Match.BaseSellingPricePaise ||
                current.BaseTicksPerUnit != line.Match.BaseTicksPerUnit)
                throw new ArgumentException("Product configuration changed. Reload the cart item.");
            long baseTicks = QuantityConversion.ToBaseTicks(line.QuantityTicks, current.Unit.TicksPerUnit,
                current.BaseTicksPerUnit, current.Unit.Numerator, current.Unit.Denominator);
            long gross = current.QuoteGross(line.QuantityTicks)
                ?? throw new ArgumentException("Set a selling price before checkout.");
            if (gross != line.GrossPaise || baseTicks != line.BaseTicks)
                throw new ArgumentException("Cart quantity or price changed. Review the item.");
            total = checked(total + gross);
            if (total > QuantityConversion.MaximumLinePaise)
                throw new ArgumentException("Cart total exceeds the supported range.");
        }
        if (total != expectedTotal) throw new ArgumentException("Cart total changed. Review before payment.");
        if (exchangeCredit < 0 || exchangeCredit > total) throw new ArgumentException("Invalid exchange credit.");
        if (roundCash && (scope.Currency != "INR" || credit || exchangeCredit != 0 || upi != 0 || upiConfirmed))
            throw new ArgumentException("Cash round-off requires an INR full-cash sale.");
        long payable = CashRoundOff.SalePayable(total, scope.Currency, roundCash);
        return SaleSettlement.Calculate(payable - exchangeCredit, cash, upi, tender, credit, upiConfirmed);
    }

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
