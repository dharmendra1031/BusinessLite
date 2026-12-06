namespace BusinessLite.Core.Products;

public sealed record PosSettlement(long CashPaise, long UpiPaise, long TenderPaise, long ChangePaise, long OutstandingPaise)
{
    public long PaidPaise => CashPaise + UpiPaise;
}

// Pure allocation rules, not permission or customer validation. The future posting
// boundary must independently authorize credit and verify the selected customer.
public static class SaleSettlement
{
    public static PosSettlement Calculate(long total, long cash, long upi, long tender,
        bool credit, bool upiConfirmed)
    {
        const long max = QuantityConversion.MaximumLinePaise;
        if (total is < 0 or > max || cash < 0 || upi < 0 || tender is < 0 or > max ||
            cash > total || upi > total - cash || tender < cash || (cash == 0 && tender != 0))
            throw new ArgumentException("Invalid payment allocation or cash tender.");
        if (upiConfirmed != (upi > 0))
            throw new ArgumentException("Confirm the received UPI amount before checkout.");
        long outstanding = total - cash - upi;
        if ((!credit && outstanding != 0) || (credit && outstanding == 0 && total != 0))
            throw new ArgumentException("Payment allocations do not match the selected credit mode.");
        return new(cash, upi, tender, tender - cash, outstanding);
    }
}

public sealed record InvoiceBalance(long NetInvoicePaise, long NetPaidPaise)
{
    public long OutstandingPaise => checked(NetInvoicePaise - NetPaidPaise);
    public bool IsValid => NetInvoicePaise is >= 0 and <= QuantityConversion.MaximumLinePaise &&
        NetPaidPaise >= 0 && NetPaidPaise <= NetInvoicePaise;
    public string PaymentStatus => !IsValid ? "Invalid" :
        OutstandingPaise == 0 ? "Paid" : NetPaidPaise == 0 ? "Unpaid" : "Partial";

    public bool CanCollect(long amount, long expectedOutstanding) =>
        IsValid && amount > 0 && expectedOutstanding == OutstandingPaise && amount <= OutstandingPaise;

    public bool CanAdjustUnpaid(long amount) => IsValid && amount >= 0 && amount <= OutstandingPaise;
}
