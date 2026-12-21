using System.IO;
using System.Windows;
using System.Windows.Controls;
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
            if (pos.FindName("autoPrint") is not null)
                throw new InvalidOperationException("POS must not expose a printer configuration toggle.");
            pos.Show();
            await pos.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            for (int attempt = 0; attempt < 100 && pos.resultRows.Length < 12 && !pos.AccessDenied; attempt++)
                await Task.Delay(50);
            if (pos.resultRows.Length < 12 || pos.AccessDenied)
                throw new InvalidOperationException("POS product catalogue did not load.");
            if (pos.FindName("addProductButton") is not null || pos.FindName("units") is not null ||
                pos.FindName("quantity") is not null)
                throw new InvalidOperationException("Permanent catalogue entry footer must be removed.");
            if (pos.FindName("cartQuantity") is not null || pos.FindName("updateQuantity") is not null ||
                pos.FindName("removeLineButton") is not null)
                throw new InvalidOperationException("Duplicate cart quantity footer still exists.");
            var biscuit = pos.resultRows.Single(r => r.Source.Name == "बिस्कुट 10");
            await pos.ToggleFavouriteAsync(biscuit);
            await pos.BrowseFavouritesAsync();
            if (pos.resultRows.Length != 1 || pos.resultRows[0].Name != "बिस्कुट 10" || !pos.resultRows[0].IsFavourite)
                throw new InvalidOperationException("Favourite product filter failed.");
            var persisted = new PosFavouriteStore(workspace.DatabasePath, scope.BusinessId, scope.LocationId);
            if (!persisted.Contains(biscuit.Source.Id))
                throw new InvalidOperationException("Favourite was not persisted.");
            await pos.OpenProductAsync(pos.resultRows[0], forceQuantity: false);
            await pos.ToggleFavouriteAsync(pos.resultRows[0]);
            if (pos.resultRows.Length != 0) throw new InvalidOperationException("Favourite removal failed.");
            await pos.BrowseCategoryAsync(null);
            if (pos.cart.Lines.Count != 1 || pos.cart.TotalPaise != 1000)
                throw new InvalidOperationException("Piece product must add directly.");
            foreach (var name in new[] { "अरहर दाल", "चीनी" })
            {
                var row = pos.resultRows.Single(r => r.Source.Name == name);
                bool confirmed = false;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
                timer.Tick += (_, _) =>
                {
                    if (pos.OwnedWindows.OfType<Window>().FirstOrDefault(w => w.IsVisible) is not { Content: StackPanel panel }) return;
                    var confirm = panel.Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<Button>())
                        .SingleOrDefault(b => b.IsDefault);
                    if (confirm is null || !confirm.IsEnabled) return;
                    timer.Stop();
                    confirmed = true;
                    confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                };
                timer.Start();
                try { await pos.OpenProductAsync(row, forceQuantity: false); }
                finally { timer.Stop(); }
                if (!confirmed) throw new InvalidOperationException("Measured product must open quantity confirmation.");
            }
            if (pos.cart.Lines.Count != 3 || pos.cart.TotalPaise != 19500)
                throw new InvalidOperationException("POS preview cart total is incorrect.");
            pos.paymentOpen = true;
            try
            {
                pos.FullCash(pos.cashMode, new RoutedEventArgs());
                Button note = pos.cashShortcuts.Children.OfType<Button>().Single(b => b.Tag as string == "100");
                const long expectedPayable = 19500;
                if (pos.ReadPaymentAmounts().Tender != expectedPayable)
                    throw new InvalidOperationException("Cash preset did not suggest the bill total.");
                pos.CashNoteClick(note, new RoutedEventArgs());
                if (pos.ReadPaymentAmounts().Tender != 10000)
                    throw new InvalidOperationException("The first note must replace the suggested tender.");
                pos.CashNoteClick(note, new RoutedEventArgs());
                var (cash, upi, received) = pos.ReadPaymentAmounts();
                if (cash != expectedPayable || received != 20000 ||
                    pos.ReadPaymentQuote(cash, upi, received).ChangePaise != 500)
                    throw new InvalidOperationException("Two 100-rupee notes must give five rupees change on a 195-rupee bill.");
                pos.ExactCashClick(pos.exactCashButton, new RoutedEventArgs());
                if (pos.ReadPaymentAmounts().Tender != expectedPayable)
                    throw new InvalidOperationException("Exact cash must reset the received amount.");
            }
            finally { pos.paymentOpen = false; }
            var group = pos.categoryTiles.Items.Cast<PosCategoryDisplay>().Single(c => c.Name == "राशन");
            if (group.Photo is null) throw new InvalidOperationException("Stored group photo did not decode.");
            await pos.BrowseCategoryAsync(group.Id);
            var subgroup = pos.categoryTiles.Items.Cast<PosCategoryDisplay>().Single(c => c.Name == "दालें");
            await pos.BrowseCategoryAsync(subgroup.Id);
            var category = pos.categoryTiles.Items.Cast<PosCategoryDisplay>().Single(c => c.Name == "अरहर");
            await pos.BrowseCategoryAsync(category.Id);
            if (pos.resultRows.Length != 1 || pos.resultRows[0].Name != "अरहर दाल" || pos.resultRows[0].Photo is null)
                throw new InvalidOperationException("Visual category drill-down or stored product photo failed.");
            if ((pos.groupChoice.SelectedItem as HierarchyOption)?.Id != group.Id ||
                (pos.subGroupChoice.SelectedItem as HierarchyOption)?.Id != subgroup.Id ||
                (pos.categoryChoice.SelectedItem as HierarchyOption)?.Id != category.Id)
                throw new InvalidOperationException("Hierarchy selectors do not match the photo path.");
            await pos.BrowseBrandAsync("Local");
            if (pos.resultRows.Length != 1 || pos.resultRows[0].Name != "अरहर दाल" ||
                (pos.brandChoice.SelectedItem as BrandOption)?.Key != "Local")
                throw new InvalidOperationException("Combined brand/category filter failed.");
            pos.search.Text = "बिस्कुट";
            await pos.SearchAsync();
            if (pos.resultRows.Length != 1 || pos.resultRows[0].Name != "बिस्कुट 10")
                throw new InvalidOperationException("Global search from selected category failed.");
            await pos.BrowseBrandAsync(null);
            await pos.BrowseCategoryAsync(null);
            if (pos.resultRows.Length < 12 || pos.cart.TotalPaise != 19500)
                throw new InvalidOperationException("Category reset lost products or cart.");
            if (pos.catalogueFilters.IsExpanded)
                throw new InvalidOperationException("Catalogue filters must start collapsed.");
            pos.catalogueFilters.IsExpanded = true;
            pos.UpdateLayout();
            if (!pos.groupChoice.IsVisible || !pos.brandChoice.IsVisible || !pos.categoryTiles.IsVisible)
                throw new InvalidOperationException("Expanded filters must retain category and brand controls.");
            pos.catalogueFilters.IsExpanded = false;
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
                    FrameworkElement catalogue = cards ? pos.cardScroll : pos.products;
                    if (size == "compact" && (pos.catalogueFilters.IsExpanded ||
                        !catalogue.IsVisible || catalogue.ActualHeight < 150))
                        throw new InvalidOperationException($"Compact POS product viewport is too short: {catalogue.ActualHeight:0}.");
                    if (size == "compact")
                        pos.AssertCompactCart();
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
    private void AssertCompactCart()
    {
        if (basket.Template.FindName("DG_ScrollViewer", basket) is not ScrollViewer scroll ||
            scroll.Template.FindName("PART_ScrollContentPresenter", scroll) is not ScrollContentPresenter viewport)
            throw new InvalidOperationException("Cart scroll viewport is unavailable.");
        var visibleRows = new Rect(0, 0, viewport.ActualWidth, viewport.ActualHeight);
        for (int i = 0; i < 3; i++)
        {
            if (basket.ItemContainerGenerator.ContainerFromIndex(i) is not DataGridRow row)
                throw new InvalidOperationException($"Compact POS cart row {i + 1} is not realized.");
            var bounds = row.TransformToAncestor(viewport).TransformBounds(new Rect(row.RenderSize));
            if (bounds.Top < -1 || bounds.Bottom > visibleRows.Bottom + 1 || bounds.Height <= 0)
                throw new InvalidOperationException($"Compact POS hides cart row {i + 1}: {bounds.Bottom:0}/{visibleRows.Bottom:0}.");
        }
        var screen = (FrameworkElement)Content;
        var pay = paymentButton.TransformToAncestor(screen).TransformBounds(new Rect(paymentButton.RenderSize));
        if (pay.Height < 60 || !new Rect(screen.RenderSize).Contains(pay))
            throw new InvalidOperationException("Compact POS payment button is clipped.");
    }
}
