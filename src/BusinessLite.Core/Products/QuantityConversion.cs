using System.Globalization;

namespace BusinessLite.Core.Products;

// All quantities are integer ticks. Factors describe whole units, not ticks.
public static class QuantityConversion
{
    public const long MaximumQuantityTicks = 1_000_000_000_000;
    public const long MaximumFactor = 1_000_000_000;
    public const int MaximumTicksPerUnit = 1_000_000;
    public const long MaximumLinePaise = 1_000_000_000_000;

    // Shared input parsing for purchase and inventory quantities and amounts.
    internal static long ParseScaled(string text, int scale, long max)
    {
        if (!decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value)
            || value < 0 || value > (decimal)max / scale || value * scale != decimal.Truncate(value * scale))
            throw new ArgumentException("Enter a valid quantity or amount with supported precision.");

        return (long)(value * scale);
    }

    internal static string FormatQuantity(decimal quantity) =>
        quantity.ToString("0.######", CultureInfo.InvariantCulture);

    public static long ToBaseTicks(long quantityTicks, int selectedTicksPerUnit,
        int baseTicksPerUnit, long numerator, long denominator)
    {
        ValidateQuantity(quantityTicks);
        ValidateScale(selectedTicksPerUnit);
        ValidateScale(baseTicksPerUnit);
        ValidateFactor(numerator);
        ValidateFactor(denominator);

        Int128 dividend = (Int128)quantityTicks * numerator * baseTicksPerUnit;
        Int128 divisor = (Int128)denominator * selectedTicksPerUnit;
        if (dividend % divisor != 0)
            throw new ArgumentException("Quantity cannot be represented exactly in the target unit.");

        Int128 result = dividend / divisor;
        if (result < 1 || result > MaximumQuantityTicks)
            throw new ArgumentOutOfRangeException(nameof(quantityTicks), "Converted quantity exceeds the supported range.");

        return (long)result;
    }

    public static long FromBaseTicks(long baseQuantityTicks, int selectedTicksPerUnit,
        int baseTicksPerUnit, long numerator, long denominator)
        => ToBaseTicks(baseQuantityTicks, baseTicksPerUnit, selectedTicksPerUnit, denominator, numerator);

    // Pass base ticks and base price for derived pricing, or selected ticks
    // and the selected-unit price for an explicit override. Round only once.
    public static long CalculateGross(long quantityTicks, int ticksPerUnit, long pricePaise)
    {
        ValidateQuantity(quantityTicks);
        ValidateScale(ticksPerUnit);
        if (pricePaise is < 1 or > 100_000_000_000)
            throw new ArgumentOutOfRangeException(nameof(pricePaise));

        Int128 amount = (Int128)quantityTicks * pricePaise;
        Int128 quotient = amount / ticksPerUnit;
        if ((amount % ticksPerUnit) * 2 >= ticksPerUnit)
            quotient++;

        if (quotient > MaximumLinePaise)
            throw new ArgumentOutOfRangeException(nameof(quantityTicks), "Line amount exceeds the supported range.");

        return (long)quotient;
    }

    private static void ValidateQuantity(long ticks)
    {
        if (ticks is < 1 or > MaximumQuantityTicks)
            throw new ArgumentOutOfRangeException(nameof(ticks));
    }

    private static void ValidateScale(int ticksPerUnit)
    {
        if (ticksPerUnit is < 1 or > MaximumTicksPerUnit)
            throw new ArgumentOutOfRangeException(nameof(ticksPerUnit));
    }

    private static void ValidateFactor(long factor)
    {
        if (factor is < 1 or > MaximumFactor)
            throw new ArgumentOutOfRangeException(nameof(factor));
    }
}
