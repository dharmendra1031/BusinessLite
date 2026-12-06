namespace BusinessLite.Core.Products;

public static class BarcodeNormalizer
{
    // Numeric 8/12/13/14-digit codes are treated as GTIN candidates.
    // A valid checksum does not establish manufacturer identity.
    public static string? Normalize(string? input)
    {
        string code = (input ?? "").Trim().ToUpperInvariant();
        if (code.Length == 0)
            return null;

        if (code.Length > 128 || code.Any(char.IsControl) || code.Any(char.IsWhiteSpace))
            throw new ArgumentException("Barcode must be 1–128 characters without embedded spaces or control characters.");

        if (IsGtinCandidate(code))
            return TryCanonicalGtin(code) ?? throw new ArgumentException("Barcode check digit is invalid.");

        return code;
    }

    private static bool IsGtinCandidate(string code) =>
        (code.Length is 8 or 12 or 13 or 14) && code.All(c => c is >= '0' and <= '9');

    internal static string? TryCanonicalGtin(string code)
    {
        if (!IsGtinCandidate(code))
            return null;

        int sum = 0;
        int weight = 3;
        for (int index = code.Length - 2; index >= 0; index--)
        {
            sum += (code[index] - '0') * weight;
            weight = 4 - weight;
        }

        if ((10 - sum % 10) % 10 != code[^1] - '0')
            return null;

        return code.PadLeft(14, '0');
    }
}
