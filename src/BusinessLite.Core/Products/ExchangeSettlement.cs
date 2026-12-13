namespace BusinessLite.Core.Products;

// A return first reduces the original invoice's outstanding debt. Only the
// remaining refundable value can fund the replacement invoice. This is a
// non-cash credit transfer, not an extra cash/UPI receipt.
internal sealed record ExchangeSettlement(long ReturnValue, long OriginalDebtAdjustment, long ReplacementTotal,
    long CreditToReplacement, long AmountToCollect, long AmountToRefund)
{
    internal static ExchangeSettlement Calculate(long originalNet, long originalReceived,
        long returnValue, long replacementTotal)
    {
        var original = new InvoiceBalance(originalNet, originalReceived);
        if (!original.IsValid || returnValue < 0 || returnValue > originalNet ||
            replacementTotal is < 0 or > QuantityConversion.MaximumLinePaise)
            throw new ArgumentException("Invalid exchange invoice or return value.");
        long debt = Math.Min(returnValue, original.OutstandingPaise);
        long availableCredit = returnValue - debt;
        long transfer = Math.Min(availableCredit, replacementTotal);
        return new(returnValue, debt, replacementTotal, transfer, replacementTotal - transfer, availableCredit - transfer);
    }
}
