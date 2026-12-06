using BusinessLite.Core.Setup;

namespace BusinessLite.Core.Products;

// Factors always express whole alternate units in whole base units, not ticks.
public sealed record AlternateUnitDraft(string UnitCode, long Numerator, long Denominator = 1);

public sealed record StagedProductUnit(string UnitCode, long Numerator, long Denominator, bool IsBase, int TicksPerUnit);

internal sealed record ValidatedAlternateUnit(StandardUnit Unit, long Numerator, long Denominator);

internal static class ProductUnitConversion
{
    private const long MaximumFactor = 1_000_000_000;

    internal static IReadOnlyList<ValidatedAlternateUnit> Validate(
        StandardUnit baseUnit, IReadOnlyList<AlternateUnitDraft>? drafts)
    {
        if (drafts is null || drafts.Count == 0)
            return Array.Empty<ValidatedAlternateUnit>();

        var units = OwnerPreviewSession.StandardUnits;
        if (drafts.Count >= units.Count)
            throw new ArgumentException("Too many alternate units.");

        var seen = new HashSet<string>(StringComparer.Ordinal) { baseUnit.Code };
        var result = new List<ValidatedAlternateUnit>();
        foreach (var draft in drafts)
        {
            ArgumentNullException.ThrowIfNull(draft);
            string code = (draft.UnitCode ?? "").Trim().ToUpperInvariant();
            var unit = units.SingleOrDefault(candidate => candidate.Code == code)
                ?? throw new ArgumentException("Select a standard alternate unit.");

            if (!seen.Add(unit.Code))
                throw new ArgumentException("A product unit can only be configured once.");

            if (draft.Numerator is < 1 or > MaximumFactor ||
                draft.Denominator is < 1 or > MaximumFactor)
                throw new ArgumentException("Conversion factors must be positive and within the supported range.");

            long divisor = GreatestCommonDivisor(draft.Numerator, draft.Denominator);
            long numerator = draft.Numerator / divisor;
            long denominator = draft.Denominator / divisor;

            ValidateDimension(baseUnit, unit, numerator, denominator);

            // One whole alternate unit must produce an exact number of base ticks.
            if (checked(numerator * baseUnit.TicksPerUnit) % denominator != 0)
                throw new ArgumentException("One alternate unit is not exactly representable in the base unit.");

            result.Add(new ValidatedAlternateUnit(unit, numerator, denominator));
        }

        return result.AsReadOnly();
    }

    private static void ValidateDimension(StandardUnit baseUnit, StandardUnit alternate,
        long numerator, long denominator)
    {
        // Packaging can contain a product-specific number of base units.
        // A package base is ambiguous: choose a measurable base before adding conversions.
        if (baseUnit.Dimension == "Package")
            throw new ArgumentException("Use a non-package base unit before configuring alternate units.");

        if (alternate.Dimension == "Package")
        {
            if (alternate.Code == "DOZEN" &&
                (baseUnit.Dimension != "Count" || numerator != 12 || denominator != 1))
                throw new ArgumentException("A dozen must contain exactly 12 count units.");

            return;
        }

        if (baseUnit.Dimension != alternate.Dimension)
            throw new ArgumentException("Alternate and base unit dimensions do not match.");

        if (baseUnit.Dimension == "Count")
            throw new ArgumentException("Different count units require explicit packaging, not a count conversion.");

        long baseScale = MetricScale(baseUnit.Code);
        long alternateScale = MetricScale(alternate.Code);
        if (checked(numerator * baseScale) != checked(denominator * alternateScale))
            throw new ArgumentException("Use the exact standard metric conversion.");
    }

    private static long MetricScale(string code) => code switch
    {
        "G" or "ML" or "CM" => 1,
        "KG" or "LTR" => 1_000,
        "QTL" => 100_000,
        "MTR" => 100,
        _ => throw new ArgumentException("Unsupported metric unit.")
    };

    private static long GreatestCommonDivisor(long left, long right)
    {
        while (right != 0)
        {
            long remainder = left % right;
            left = right;
            right = remainder;
        }

        return left;
    }
}
