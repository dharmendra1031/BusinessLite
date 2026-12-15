using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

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
        Check(new StagedProductUnit("BAG", 25, 1, false, 1).Label("KG") == "BAG (25 KG)" &&
            new StagedProductUnit("BAG", 50, 1, false, 1).Label("KG") == "BAG (50 KG)", "Different bag factors remain distinguishable");
        Check(new StagedProductUnit("KG", 1, 1, true, 1000).Label("KG") == "KG", "Base label remains simple");
        var kiranaUnits = ProductUnitConversion.Validate(OwnerPreviewSession.StandardUnits.Single(u => u.Code == "PCS"),
            [new("CASE", 24), new("CARTON", 48), new("BUNDLE", 10), new("STRIP", 12), new("TIN", 6)]);
        Check(kiranaUnits.Count == 5 && kiranaUnits.All(u => u.Unit.Dimension == "Package"), "Kirana packing definitions");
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
        FinancialVolume();
        StockValueReconciliation();
        CashRoundingReconciliation();
    }

    private static void CashRoundingReconciliation()
    {
        // All paise remainders and several large invoice bases, exact integer expectations.
        foreach (long whole in new long[] { 100, 3300, 1_000_000_000, QuantityConversion.MaximumLinePaise - 100 })
        {
            for (int remainder = 0; remainder < 100; remainder++)
            {
                long total = whole + remainder;
                long expected = whole + (remainder >= 50 ? 100 : 0);
                if (CashRoundOff.SalePayable(total, "INR", true) != expected ||
                    CashRoundOff.SalePayable(total, "INR", false) != total ||
                    CashRoundOff.SalePayable(total, "KWD", true) != total)
                    throw new InvalidOperationException("Cash rounding policy mismatch.");
            }
        }
        Check(CashRoundOff.SalePayable(0, "INR", true) == 0 &&
            CashRoundOff.SalePayable(50, "INR", true) == 100 &&
            CashRoundOff.SalePayable(QuantityConversion.MaximumLinePaise, "INR", true) == QuantityConversion.MaximumLinePaise,
            "Cash rounding zero, half-rupee and maximum");
        for (long n = 1; n < 50; n++)
            Reject<ArgumentException>(() => CashRoundOff.SalePayable(n, "INR", true), "Positive sale cannot round to free");
        Reject<ArgumentOutOfRangeException>(() => CashRoundOff.SalePayable(-1, "INR", true), "Negative sale rejected");
        Reject<ArgumentOutOfRangeException>(() => CashRoundOff.SalePayable(QuantityConversion.MaximumLinePaise + 1, "INR", true), "Maximum sale guard");

        Check(CashRoundOff.ReturnPayable(3320, 0, 1660, true) == 1700 &&
            CashRoundOff.ReturnPayable(3320, 1660, 1660, true) == 1600,
            "33.20 cash sale refunds exactly 33.00");
        Check(CashRoundOff.ReturnPayable(3320, 0, 1660, false) == 1660 &&
            CashRoundOff.ReturnPayable(3320, 1660, 1660, false) == 1660,
            "Legacy and exact payment returns unchanged");
        Reject<ArgumentException>(() => CashRoundOff.ReturnPayable(3320, 3000, 321, true), "Over-return rejected");

        // Test ten million rounded invoices, with three partial returns per invoice.
        // Synthetic arithmetic only: no database rows or permanent storage are created.
        long raw = 0, paid = 0, returned = 0, adjustment = 0;
        for (int i = 0; i < 10_000_000; i++)
        {
            long total = 1950 + i % 100;
            long final = CashRoundOff.SalePayable(total, "INR", true);
            long a = total / 3, c = total - 2 * a;
            long first = CashRoundOff.ReturnPayable(total, 0, a, true);
            long second = CashRoundOff.ReturnPayable(total, a, a, true);
            long third = CashRoundOff.ReturnPayable(total, 2 * a, c, true);
            if (first + second + third != final || first % 100 != 0 || second % 100 != 0 || third % 100 != 0)
                throw new InvalidOperationException("Cash return reconciliation mismatch.");
            raw = checked(raw + total);
            paid = checked(paid + final);
            adjustment = checked(adjustment + final - total);
            returned = checked(returned + first + second + third);
        }
        Check(raw == 19_995_000_000L && paid == 20_000_000_000L &&
            adjustment == 5_000_000L && raw + adjustment == paid && returned == paid,
            "Ten million rounded invoices and thirty million partial refunds reconcile");
        Console.WriteLine("FINANCIAL cash_rounding_invoices=10000000; cash_paise=20000000000; roundoff_paise=5000000; reconciliation_difference_paise=0");
    }

    private static void StockValueReconciliation()
    {
        const int cycles = 1_000_000;
        long purchased = 0, allocated = 0;
        for (int i = 0; i < cycles; i++)
        {
            // Synthetic two-receipt stock pool with varying fractional average cost.
            long value = 10_000 + i % 997;
            var balance = new SaleStockBalance(1, 1, 1000, value, 0);
            purchased = checked(purchased + value);
            foreach (long quantity in new long[] { 123, 234, 1, 642 })
            {
                long cost = balance.AllocateCost(quantity)
                    ?? throw new InvalidOperationException("Known stock cost missing.");
                if (cost < 0 || cost > balance.Value!.Value)
                    throw new InvalidOperationException("Stock cost exceeds remaining value.");
                balance.Ticks -= quantity;
                balance.Value -= cost;
                allocated = checked(allocated + cost);
            }
            if (balance.Ticks != 0 || balance.Value != 0)
                throw new InvalidOperationException("Residual stock quantity or value.");
        }
        Check(purchased == allocated, "One million stock cost pools reconcile to the paise");

        var large = new SaleStockBalance(1, 1, 1_000_000_000_000, 1_000_000_000_000, 0);
        Check(large.AllocateCost(500_000_000_000) == 500_000_000_000,
            "Wide stock cost allocation without Int64 overflow");
        var unknown = new SaleStockBalance(1, 1, 1000, null, 0);
        Check(unknown.AllocateCost(500) is null, "Unknown stock cost remains unknown");
        Reject<InvalidOperationException>(() => large.AllocateCost(1_000_000_000_001), "Insufficient stock rejected");
        Console.WriteLine("FINANCIAL stock_cost_cycles=1000000; reconciliation_difference_paise=0");
    }

    private static void FinancialVolume()
    {
        const int count = 10_000_000;
        const long expected = 20_000_000_000L;
        long sales = 0, cash = 0, upi = 0, due = 0, refunded = 0;
        for (int i = 0; i < count; i++)
        {
            // 500 g at 39.99 per kg is 19.995 rupees; posted amount is 20.00.
            long total = QuantityConversion.CalculateGross(500, 1000, 3999);
            long cashPart = i % 4 == 0 ? total : i % 4 == 2 ? 750 : 0;
            long upiPart = i % 4 == 1 ? total : i % 4 == 2 ? 500 : 0;
            var payment = SaleSettlement.Calculate(total, cashPart, upiPart, cashPart,
                cashPart + upiPart < total, upiPart > 0);
            sales = checked(sales + total);
            cash = checked(cash + payment.CashPaise);
            upi = checked(upi + payment.UpiPaise);
            due = checked(due + payment.OutstandingPaise);
            long first = ReturnQuantityState.Portion(total, 500, 0, 123);
            long second = ReturnQuantityState.Portion(total, 500, 123, 234);
            long third = ReturnQuantityState.Portion(total, 500, 357, 143);
            if (first + second + third != total)
                throw new InvalidOperationException("Partial return amount mismatch.");
            refunded = checked(refunded + first + second + third);
        }
        Check(sales == expected && cash == 6_875_000_000L && upi == 6_250_000_000L &&
            due == 6_875_000_000L && sales == cash + upi + due && refunded == sales,
            "Ten million calculations, 20 crore turnover, exact payment and return reconciliation");
        long big = QuantityConversion.CalculateGross(1_000, 1, 1_000_000);
        Check(big == 1_000_000_000L && SaleSettlement.Calculate(big, 0, big, 0, false, true).PaidPaise == big,
            "One crore invoice amount");
        Console.WriteLine("FINANCIAL arithmetic invoices=10000000; sales_paise=20000000000; reconciliation_difference_paise=0");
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
