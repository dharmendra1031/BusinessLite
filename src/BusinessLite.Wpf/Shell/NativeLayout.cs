using System.Windows;
using System.Windows.Controls;

namespace BusinessLite.Wpf;

// Native resize calculations only; no navigation, authentication or persistence.
internal static class NativeLayout
{
    internal static void FitWorkArea(Window window)
    {
        var area = SystemParameters.WorkArea;
        window.MinWidth = Math.Min(640, area.Width); window.MinHeight = Math.Min(460, area.Height);
        window.Width = Math.Min(window.Width, area.Width); window.Height = Math.Min(window.Height, area.Height);
        window.Left = Math.Clamp(window.Left, area.Left, Math.Max(area.Left, area.Right - window.Width));
        window.Top = Math.Clamp(window.Top, area.Top, Math.Max(area.Top, area.Bottom - window.Height));
    }

    internal static double FitWidth(StackPanel body, double preferred)
        => Math.Min(preferred, Math.Max(220, (body.ActualWidth > 0 ? body.ActualWidth : 680) - 12));

    internal static void FitPage(StackPanel body, Grid contentHost, ProductListView products, ProductEditorView editor, bool workspaceOpen)
    {
        body.HorizontalAlignment = workspaceOpen ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        body.MaxWidth = workspaceOpen ? double.PositiveInfinity : 460;
        if (products.Parent is not null)
        {
            products.Width = FitWidth(body, 1200);
            double viewport = contentHost.RowDefinitions[0].ActualHeight;
            double header = products.listHeader.ActualHeight > 0 ? products.listHeader.ActualHeight : 150;
            // Exclude the persistent footer and body/card margins, not the list itself.
            products.productGrid.Height = Math.Max(160, viewport - header - 70);
        }
        if (editor.Parent is not null)
            editor.ResizeFor(body);

        foreach (var element in body.Children)
        {
            if (element is LoginView or OwnerSelectionView)
            {
                // Measure from the host, not the centered form's own width. The latter
                // repeatedly subtracts padding when layout raises SizeChanged.
                double hostWidth = contentHost.ActualWidth > 0 ? contentHost.ActualWidth : 460;
                double gutter = body.Margin.Left + body.Margin.Right + SystemParameters.VerticalScrollBarWidth;
                ((FrameworkElement)element).Width = Math.Clamp(hostWidth - gutter, 0, 440);
            }

            if (element is BusinessSetupView setup)
                setup.ResizeFor(body);

            if (element is LicenceView licence)
                licence.ResizeFor(body);

            if (element is DashboardView dashboard)
                dashboard.ResizeFor(body);

            if (element is Border card && card.Tag is double width) card.Width = FitWidth(body, width);
            if (element is WrapPanel row)
                foreach (var child in row.Children)
                    if (child is Border grouped && grouped.Tag is double preferred) grouped.Width = FitWidth(body, preferred);
        }
    }
}
