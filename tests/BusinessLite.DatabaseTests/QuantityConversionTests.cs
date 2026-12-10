using BusinessLite.Core.Products;

internal static class QuantityConversionTests
{
    internal static void Run()
    {
        Check(QuantityConversion.ParseScaled(" 100.50 ", 100, QuantityConversion.MaximumLinePaise) == 10050, "Payment amount parsing");
        Check(QuantityConversion.ParseScaled("1.250", 1000, QuantityConversion.MaximumQuantityTicks) == 1250, "Fractional quantity parsing");
        Check(QuantityConversion.ParseScaled("0", 100, 10000) == 0, "Zero payment or counted stock");
        Check(QuantityConversion.ParseScaled("100", 100, 10000) == 10000, "Maximum input");
        Reject<ArgumentException>(() => QuantityConversion.ParseScaled("-1", 100, 10000), "Negative input");
        Reject<ArgumentException>(() => QuantityConversion.ParseScaled("1.001", 100, 10000), "Excess precision");
        Reject<ArgumentException>(() => QuantityConversion.ParseScaled("100.01", 100, 10000), "Input exceeds maximum");
        Reject<ArgumentException>(() => QuantityConversion.ParseScaled("", 100, 10000), "Blank input");

        Check(ProductApplicationService.FormatPrice(10050) == "100.50", "Amount formatting");
        Check(ProductApplicationService.FormatPrice(0) == "0.00", "Zero amount formatting");
        Check(ProductApplicationService.FormatPrice(null) == "Not set", "Unset price formatting");
        Check(QuantityConversion.FormatQuantity(1.250m) == "1.25", "Fractional quantity formatting");
        Check(QuantityConversion.FormatQuantity(0.000001m) == "0.000001", "Six-decimal quantity formatting");

        long received = QuantityConversion.ToBaseTicks(10_000, 1000, 1000, 100, 1)
            + QuantityConversion.ToBaseTicks(25_000, 1000, 1000, 1, 1);
        long sold = QuantityConversion.ToBaseTicks(1, 1, 1000, 50, 1)
            + QuantityConversion.ToBaseTicks(2250, 1000, 1000, 1, 1);
        Check(received == 1_025_000 && sold == 52_250 && received - sold == 972_750, "Mixed-unit reconciliation");
        long grams = QuantityConversion.ToBaseTicks(250, 1, 1000, 1, 1000);
        Check(grams == 250 && QuantityConversion.FromBaseTicks(grams, 1, 1000, 1, 1000) == 250, "Gram round trip");
        Check(QuantityConversion.ToBaseTicks(12, 1, 1, 12, 1) == 144, "Count packaging");
        Check(QuantityConversion.ToBaseTicks(1500, 1000, 1000, 1, 1) == 1500, "Fractional litre");
        Check(QuantityConversion.ToBaseTicks(50, 1, 1000, 1, 100) == 500, "Centimetre to metre");
        long oldBag = QuantityConversion.ToBaseTicks(1, 1, 1000, 50, 1);
        long newBag = QuantityConversion.ToBaseTicks(1, 1, 1000, 25, 1);
        Check(oldBag == 50_000 && newBag == 25_000 &&
            QuantityConversion.FromBaseTicks(oldBag, 1, 1000, 50, 1) == 1, "Historical factor arithmetic");
        Check(QuantityConversion.CalculateGross(250, 1000, 6000) == 1500, "250 g at 60 per kg");
        Check(QuantityConversion.CalculateGross(50_000, 1000, 6000) == 300_000, "Derived bag amount");
        Check(QuantityConversion.CalculateGross(1, 1000, 500) == 1, "Half-paise rounds up");
        Check(QuantityConversion.CalculateGross(1, 1000, 499) == 0, "Sub-half-paise rounds down");
        Check(QuantityConversion.CalculateGross(2, 1, 12_345) == 24_690, "Explicit unit price");

        Reject<ArgumentException>(() => QuantityConversion.ToBaseTicks(1, 1000, 1000, 1, 2), "Unrepresentable fraction");
        Reject<ArgumentException>(() => QuantityConversion.FromBaseTicks(1, 1, 1000, 50, 1), "Partial package rejected");
        Reject<ArgumentException>(() => QuantityConversion.ToBaseTicks(1, 1, 1, 3, 2), "Fractional count");
        Reject<ArgumentOutOfRangeException>(() => QuantityConversion.ToBaseTicks(0, 1, 1, 1, 1), "Zero quantity");
        Reject<ArgumentOutOfRangeException>(() => QuantityConversion.ToBaseTicks(1, 1, 1, 1, 0), "Zero denominator");
        Reject<ArgumentOutOfRangeException>(() => QuantityConversion.ToBaseTicks(1, 0, 1, 1, 1), "Zero scale");
        Reject<ArgumentOutOfRangeException>(() => QuantityConversion.ToBaseTicks(1_000_000_000_000,
            1, 1_000_000, 1_000_000_000, 1), "Quantity overflow rejected");
        Check(QuantityConversion.ToBaseTicks(1_000_000_000_000,
            1_000_000, 1_000_000, 1_000_000_000, 1_000_000_000) == 1_000_000_000_000,
            "Wide intermediate without Int64 overflow");
        Reject<ArgumentOutOfRangeException>(() => QuantityConversion.CalculateGross(
            1_000_000_000_000, 1, 100_000_000_000), "Line amount overflow rejected");
    }

    private static void Check(bool condition, string name)
    {
        if (!condition)
            throw new InvalidOperationException(name);

        Console.WriteLine("PASS " + name);
    }

    private static void Reject<T>(Action action, string name) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            Console.WriteLine("PASS " + name);
            return;
        }

        throw new InvalidOperationException("Expected rejection: " + name);
    }
}
