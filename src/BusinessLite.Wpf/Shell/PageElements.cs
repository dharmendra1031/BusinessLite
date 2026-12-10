using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace BusinessLite.Wpf;

// Shared native control construction and focus; feature views own their content.
internal static class PageElements
{
    private static Brush Ink => ThemePalette.Get("Ink");
    private static Brush Muted => ThemePalette.Get("Muted");
    private static Brush Teal => ThemePalette.Get("Primary");
    private static Brush Line => ThemePalette.Get("Line");

    internal static TextBlock Copy(string text, double size = 14, Brush? color = null, bool bold = false)
        => new() { Text = text, FontSize = size, Foreground = color ?? Ink, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap };

    internal static StackPanel Card(Panel parent, StackPanel body, string title, string detail, double width = 330)
    {
        var stack = new StackPanel { Margin = new Thickness(14) };
        var border = new Border
        {
            Background = Brushes.White,
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Width = NativeLayout.FitWidth(body, width),
            Tag = width,
            Child = stack,
            Margin = new Thickness(0, 0, 12, 12),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        stack.Children.Add(Copy(title, 18, Ink, true));
        var desc = Copy(detail, 13, Muted); desc.Margin = new Thickness(0, 4, 0, 7); stack.Children.Add(desc);
        parent.Children.Add(border); return stack;
    }

    internal static void Field(StackPanel panel, string name, Control control, double width = 292)
    {
        var label = Copy(name, 13, Ink, true); label.Margin = new Thickness(0, 5, 0, 4); panel.Children.Add(label);
        System.Windows.Automation.AutomationProperties.SetName(control, name);
        control.TabIndex = panel.Children.Count;
        control.Width = double.NaN; control.MaxWidth = width; control.Height = 36; control.HorizontalAlignment = HorizontalAlignment.Stretch;
        control.Margin = new Thickness(0, 0, 0, 4); panel.Children.Add(control);
    }

    internal static void FocusAndSelect(TextBox field)
    {
        field.Focus();
        field.SelectAll();
    }

    internal static bool HandleSearchShortcut(KeyEventArgs e, TextBox search)
    {
        if (e.Key != Key.F2) return false;
        FocusAndSelect(search);
        e.Handled = true;
        return true;
    }

    internal static void Primary(Panel panel, Button button)
    {
        button.Background = Teal.Clone(); button.Foreground = Brushes.White; button.HorizontalAlignment = HorizontalAlignment.Left;
        button.HorizontalContentAlignment = HorizontalAlignment.Center; button.MinWidth = 190;
        panel.Children.Add(button);
    }
}
