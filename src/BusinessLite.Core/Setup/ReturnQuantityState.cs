namespace BusinessLite.Core.Setup;

// Allocate differences of cumulative rounded amounts, not rounded independent pieces.
// When the entire original quantity is returned, amounts and cost are exactly restored.
internal sealed record ReturnQuantityState(int Number, long Original, long Base, long Net, long Gross, int Scale, long Returned)
{
    public long Remaining => Original - Returned;
    public long RemainingNet => Net - Portion(Net, Original, 0, Returned);

    internal static long Portion(long amount, long original, long prior, long quantity)
    {
        if (original <= 0 || amount < 0 || prior < 0 || quantity < 0 || prior > original || quantity > original - prior)
            throw new ArgumentException("Return quantity exceeds the original sale.");
        long Rounded(long ticks) => (long)(((Int128)amount * ticks + original / 2) / original);
        return Rounded(prior + quantity) - Rounded(prior);
    }

    internal long CumulativeBase(long quantity)
    {
        if (quantity < 0 || quantity > Original || Original <= 0)
            throw new ArgumentException("Invalid return quantity.");
        Int128 numerator = (Int128)Base * quantity;
        if (numerator % Original != 0)
            throw new ArgumentException("Return quantity cannot be represented exactly in the original base unit.");
        return (long)(numerator / Original);
    }

    internal (long BaseTicks, long Net, long Gross) Quote(long quantity)
    {
        if (quantity <= 0 || quantity > Remaining)
            throw new ArgumentException("Enter a positive quantity within the remaining sold quantity.");
        long ticks = CumulativeBase(Returned + quantity) - CumulativeBase(Returned);
        long net = Portion(Net, Original, Returned, quantity);
        long gross = Portion(Gross, Original, Returned, quantity);
        if (ticks <= 0 || net > gross) throw new ArgumentException("Return allocation is not representable.");
        return (ticks, net, gross);
    }
}
