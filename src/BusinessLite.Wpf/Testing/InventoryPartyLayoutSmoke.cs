using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Render the actual XAML with synthetic display rows. Never show the source
// window, so its Loaded handler cannot query or post against a real shop.
internal static class InventoryPartyLayoutSmoke
{
    internal static async Task VerifyAsync(Window owner, DevelopmentWorkspace workspace, OwnerBusinessPreview scope)
    {
        string? root = Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
        if (string.IsNullOrWhiteSpace(root)) return;
        bool originalHindi = ShopUi.Hindi;
        ShopUi.SelectLanguage(true);
        try
        {
            var inventory = new InventoryWindow(workspace, scope with { Modules = scope.Modules | ShopModules.Inventory });
            var stock = (DataGrid)inventory.FindName("stock");
            var movements = (DataGrid)inventory.FindName("movements");
            stock.ItemsSource = new[]
            {
                new { Name = "अरहर दाल", Unit = "KG", Quantity = "18", Value = "₹1800", State = "उपलब्ध" },
                new { Name = "चीनी", Unit = "KG", Quantity = "25", Value = "₹900", State = "उपलब्ध" }
            };
            movements.ItemsSource = new[]
            {
                new { Date = "21-12-2026", Number = "OPEN-1", Kind = "शुरुआत", Change = "+20", Balance = "20", Reason = "" },
                new { Date = "21-12-2026", Number = "INV-1", Kind = "बिक्री", Change = "-2", Balance = "18", Reason = "" }
            };
            ((TextBlock)inventory.FindName("selectedName")).Text = "अरहर दाल • KG";
            ((TextBlock)inventory.FindName("difference")).Text = "सॉफ्टवेयर में बचा माल: 18 किलो";
            ((FrameworkElement)inventory.FindName("openingPanel")).IsEnabled = true;
            ((FrameworkElement)inventory.FindName("reasonPanel")).Visibility = Visibility.Visible;
            await CaptureAsync(owner, inventory, Path.Combine(root, "inventory"), [stock, movements],
                [(FrameworkElement)inventory.FindName("save")],
                [(FrameworkElement)inventory.FindName("quantity"), (FrameworkElement)inventory.FindName("reason"), (FrameworkElement)inventory.FindName("cost")]);

            var parties = new PartyRegisterWindow(workspace, scope with { Modules = scope.Modules | ShopModules.Customer | ShopModules.Supplier });
            var register = (DataGrid)parties.FindName("register");
            register.ItemsSource = new[]
            {
                new { Contact = new { Name = "नमूना ग्राहक", Phone = "9000000001" }, Roles = "ग्राहक", Status = "चालू" },
                new { Contact = new { Name = "नमूना सप्लायर", Phone = "9000000002" }, Roles = "सप्लायर", Status = "चालू" }
            };
            await CaptureAsync(owner, parties, Path.Combine(root, "parties"), [register],
                [(FrameworkElement)parties.FindName("save"), (FrameworkElement)parties.FindName("newParty")],
                [(FrameworkElement)parties.FindName("contactName"), (FrameworkElement)parties.FindName("phone"), (FrameworkElement)parties.FindName("customer"), (FrameworkElement)parties.FindName("supplier")]);
        }
        finally { ShopUi.SelectLanguage(originalHindi); }
    }

    internal static async Task CaptureAsync(Window owner, Window source, string output, DataGrid[] lists, FrameworkElement[] actions, FrameworkElement[] requiredFields)
    {
        Directory.CreateDirectory(output);
        var visual = (FrameworkElement)source.Content;
        source.Content = null;
        var resources = source.Resources;
        var background = source.Background;
        source.Resources = new ResourceDictionary();
        // Capture the full client frame rather than a child with nonzero margins:
        // rendering the child directly clips its right/bottom edges and leaves a transparent canvas.
        var frame = new Grid { Background = background };
        frame.Children.Add(visual);
        var host = new Window
        {
            Owner = owner,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Resources = resources,
            Content = frame,
            Background = background,
            FontFamily = source.FontFamily,
            FontSize = source.FontSize,
            Width = 1366,
            Height = 768
        };
        try
        {
            host.Show();
            foreach (var (width, height, name) in new[] { (1366, 768, "wide"), (1008, 561, "compact") })
            {
                host.Width = width;
                host.Height = height;
                await host.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                host.UpdateLayout();
                if (lists.Any(list => list.ActualHeight < 90))
                    throw new InvalidOperationException($"List clipped at {name} in {output}.");
                foreach (var action in actions)
                {
                    var bounds = action.TransformToAncestor(visual).TransformBounds(new Rect(action.RenderSize));
                    if (action.ActualHeight < 44 || bounds.Top < 0 || bounds.Left < 0 ||
                        bounds.Bottom > visual.ActualHeight + 1 || bounds.Right > visual.ActualWidth + 1)
                        throw new InvalidOperationException($"Persistent action clipped at {name}: {action.Name}");
                }
                foreach (var field in requiredFields)
                {
                    if (field.Visibility != Visibility.Visible) continue; // Disabled module roles remain hidden.
                    var bounds = field.TransformToAncestor(visual).TransformBounds(new Rect(field.RenderSize));
                    if (field.ActualHeight <= 0 || bounds.Top < 0 || bounds.Left < 0 ||
                        bounds.Bottom > visual.ActualHeight + 1 || bounds.Right > visual.ActualWidth + 1)
                        throw new InvalidOperationException($"Required field clipped at {name}: {field.Name}");
                }
                var dpi = VisualTreeHelper.GetDpi(frame);
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(frame.ActualWidth * dpi.DpiScaleX),
                    (int)Math.Ceiling(frame.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                bitmap.Render(frame);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(Path.Combine(output, name + ".png"));
                encoder.Save(stream);
                File.AppendAllText(Path.Combine(output, "metrics.txt"),
                    $"{name}; client={frame.ActualWidth:0}x{frame.ActualHeight:0}; lists={string.Join(",", lists.Select(x => x.ActualHeight.ToString("0")))}" + Environment.NewLine);
            }
        }
        finally
        {
            host.Close();
            source.Close();
        }
    }
}
