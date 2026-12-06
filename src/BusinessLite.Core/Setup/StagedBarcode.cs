using BusinessLite.Core.Products;

namespace BusinessLite.Core.Setup;

public sealed partial class OwnerPreviewSession
{
    // Compatibility entry point for existing callers; no barcode logic belongs to session state.
    public static string? NormalizeBarcode(string? input) => BarcodeNormalizer.Normalize(input);

    internal static string? TryCanonicalGtin(string code) => BarcodeNormalizer.TryCanonicalGtin(code);
}
