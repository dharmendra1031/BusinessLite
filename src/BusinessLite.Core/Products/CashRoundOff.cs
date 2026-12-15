namespace BusinessLite.Core.Products;

// Pure, integer-only policy. This helper is not wired into posting until document,
// payment, reporting, refund and migration contracts are updated together.
internal static class CashRoundOff
{
    internal static long SalePayable(long totalPaise, string currency, bool fullCash)
    {
        if (totalPaise is < 0 or > QuantityConversion.MaximumLinePaise)
            throw new ArgumentOutOfRangeException(nameof(totalPaise));
        if (!fullCash || currency != "INR") return totalPaise;
        long payable = NearestRupee(totalPaise);
        if (totalPaise > 0 && payable == 0)
            throw new ArgumentException("A positive sale cannot round to zero; use exact non-cash payment.");
        return payable;
    }

    // Only use roundCash for a sale that was actually posted under this policy.
    // Exact-payment and legacy invoices must retain their original amounts.
    internal static long ReturnPayable(long originalNet, long priorNet, long returnNet, bool roundCash)
    {
        if (originalNet is < 0 or > QuantityConversion.MaximumLinePaise)
            throw new ArgumentOutOfRangeException(nameof(originalNet));
        if (priorNet < 0 || priorNet > originalNet || returnNet < 0 || returnNet > originalNet - priorNet)
            throw new ArgumentException("Return amount exceeds the original sale.");
        return roundCash
            ? NearestRupee(priorNet + returnNet) - NearestRupee(priorNet)
            : returnNet;
    }

    private static long NearestRupee(long paise) => checked((paise + 50) / 100 * 100);
}
