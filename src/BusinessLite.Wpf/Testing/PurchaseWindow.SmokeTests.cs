using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

internal sealed partial class PurchaseWindow
{
    // Isolated native layout test. The source window is never shown, so Loaded never
    // queries a supplier or posts a purchase. The visible host renders its actual XAML.
    internal static async Task VerifyLayoutAsync(Window owner, DevelopmentWorkspace workspace, OwnerBusinessPreview scope)
    {
        string? root = Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
        if (string.IsNullOrWhiteSpace(root)) return;
        string output = Path.Combine(root, "purchase");
        Directory.CreateDirectory(output);
        bool originalHindi = ShopUi.Hindi;
        ShopUi.SelectLanguage(true);
        PurchaseWindow? purchase = null;
        Window? host = null;
        try
        {
            purchase = new PurchaseWindow(workspace, scope with
            {
                Modules = scope.Modules | ShopModules.Purchase | ShopModules.Supplier | ShopModules.SupplierPayables
            });
            var visual = (FrameworkElement)purchase.Content;
            purchase.Content = null;
            var resources = purchase.Resources;
            var background = purchase.Background;
            purchase.Resources = new ResourceDictionary();
            host = new Window
            {
                Owner = owner,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
                Resources = resources,
                Content = visual,
                FontFamily = purchase.FontFamily,
                FontSize = purchase.FontSize,
                Background = background,
                Width = 1366,
                Height = 768
            };
            purchase.products.ItemsSource = new[]
            {
                new { Name = "अरहर दाल", BaseUnitCode = "KG" },
                new { Name = "चीनी", BaseUnitCode = "KG" }
            };
            purchase.basket.ItemsSource = new[]
            {
                new { Name = "अरहर दाल", Unit = "KG", Quantity = 5, Rate = "120", Amount = "600" },
                new { Name = "चीनी", Unit = "KG", Quantity = 2, Rate = "40", Amount = "80" }
            };
            purchase.selection.Text = "अरहर दाल";
            purchase.itemInfo.Text = "मूल इकाई KG • पिछला खरीद भाव ₹120";
            purchase.linePreview.Text = "कुल ₹600";
            purchase.total.Text = "₹680.00";
            purchase.lineCount.Text = "2 सामान";
            purchase.balance.Text = "पैसे देने बाकी: INR 0.00";
            host.Show();
            foreach (var (width, height, name) in new[] { (1366, 768, "wide"), (1008, 561, "compact") })
            {
                host.Width = width;
                host.Height = height;
                await host.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                host.UpdateLayout();
                if (purchase.products.ActualHeight < 90 || purchase.basket.ActualHeight < 90)
                    throw new InvalidOperationException($"Purchase lists clipped at {name}: {purchase.products.ActualHeight:0}, {purchase.basket.ActualHeight:0}.");
                var button = purchase.savePurchase;
                var bounds = button.TransformToAncestor(visual).TransformBounds(new Rect(button.RenderSize));
                if (button.ActualHeight < 44 || bounds.Top < 0 || bounds.Bottom > visual.ActualHeight + 1 ||
                    bounds.Left < 0 || bounds.Right > visual.ActualWidth + 1)
                    throw new InvalidOperationException($"Purchase Save button clipped at {name}.");
                File.AppendAllText(Path.Combine(output, "metrics.txt"),
                    $"{name}; client={visual.ActualWidth:0}x{visual.ActualHeight:0}; products={purchase.products.ActualHeight:0}; basket={purchase.basket.ActualHeight:0}; save={button.ActualHeight:0}" + Environment.NewLine);
                var dpi = VisualTreeHelper.GetDpi(visual);
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth * dpi.DpiScaleX),
                    (int)Math.Ceiling(visual.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(Path.Combine(output, name + ".png"));
                encoder.Save(stream);
            }
        }
        finally
        {
            host?.Close();
            purchase?.Close();
            ShopUi.SelectLanguage(originalHindi);
        }
    }
}
