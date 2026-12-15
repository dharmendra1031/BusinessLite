using BusinessLite.Core.Setup;
using System.IO;
using System.Windows.Media.Imaging;

namespace BusinessLite.Wpf;

internal static class CataloguePhoto
{
    internal static BitmapImage? Load(StagedProduct product)
    {
        if (string.IsNullOrEmpty(product.Sku) || product.Sku.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            return null;
        var path = Path.Combine(AppContext.BaseDirectory, "photos", $"{product.Id}-{product.Sku}.png");
        if (!File.Exists(path)) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 80;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}
