using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Included only in the isolated Smoke build. No production database is touched.
internal sealed partial class PosPreviewWindow
{
    internal static async Task CaptureSmokeAsync(Window owner, DevelopmentWorkspace workspace, OwnerBusinessPreview scope)
    {
        string? root = Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
        if (string.IsNullOrWhiteSpace(root)) return;
        string output = Path.Combine(root, "pos");
        Directory.CreateDirectory(output);
        bool originalHindi = ShopUi.Hindi;
        ShopUi.SelectLanguage(true);
        PosPreviewWindow? pos = null;
        try
        {
            pos = new PosPreviewWindow(workspace, scope)
            {
                Owner = owner,
                WindowState = WindowState.Normal,
                Width = 1280,
                Height = 720,
                ShowInTaskbar = false
            };
            pos.Show();
            await pos.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            for (int attempt = 0; attempt < 100 && pos.resultRows.Length < 12 && !pos.AccessDenied; attempt++)
                await Task.Delay(50);
            if (pos.resultRows.Length < 12 || pos.AccessDenied)
                throw new InvalidOperationException("POS product catalogue did not load.");
            foreach (var name in new[] { "अरहर दाल", "चीनी", "बिस्कुट 10" })
            {
                var row = pos.resultRows.Single(r => r.Source.Name == name);
                var result = await workspace.ReadPosPreviewProductAsync(row.Source.Id);
                if (!result.Succeeded || result.Value is not { } product)
                    throw new InvalidOperationException("POS product details did not load.");
                var unit = product.Units.Single(u => u.IsBase);
                pos.cart.Add(product.Select(unit.Id), unit.TicksPerUnit);
            }
            pos.RefreshCart();
            if (pos.cart.Lines.Count != 3 || pos.cart.TotalPaise != 19500)
                throw new InvalidOperationException("POS preview cart total is incorrect.");
            foreach (var (width, height, size) in new[] { (1280, 720, "wide"), (1024, 600, "compact") })
            {
                pos.Width = width;
                pos.Height = height;
                foreach (bool cards in new[] { false, true })
                {
                    pos.ShowCatalogueView(cards);
                    pos.UpdateLayout();
                    await pos.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    pos.UpdateLayout();
                    if (!pos.paymentButton.IsVisible || !pos.basket.IsVisible || pos.ActualWidth <= 0 || pos.ActualHeight <= 0)
                        throw new InvalidOperationException("POS primary actions are not visible.");
                    var visual = (FrameworkElement)pos.Content;
                    var dpi = VisualTreeHelper.GetDpi(visual);
                    int pixelWidth = (int)Math.Ceiling(visual.ActualWidth * dpi.DpiScaleX);
                    int pixelHeight = (int)Math.Ceiling(visual.ActualHeight * dpi.DpiScaleY);
                    var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                    bitmap.Render(visual);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    string filename = "pos-" + size + (cards ? "-cards" : "-list");
                    using (var file = File.Create(Path.Combine(output, filename + ".png"))) encoder.Save(file);
                    File.AppendAllText(Path.Combine(output, "metrics.txt"),
                        $"{filename}; client={visual.ActualWidth:0}x{visual.ActualHeight:0}; dpi={dpi.PixelsPerInchX:0}x{dpi.PixelsPerInchY:0}; items={pos.resultRows.Length}; cart={pos.cart.Lines.Count}; totalPaise={pos.cart.TotalPaise}{Environment.NewLine}");
                }
            }
        }
        finally
        {
            if (pos is not null)
            {
                pos.cart.Clear();
                pos.Close();
            }
            ShopUi.SelectLanguage(originalHindi);
        }
    }
}
