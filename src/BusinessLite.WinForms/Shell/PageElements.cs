namespace BusinessLite.WinForms;

// Shared native control construction; feature views own their content.
internal static class PageElements
{
    private static Color Ink => ThemePalette.Ink;
    private static Color Muted => ThemePalette.Muted;
    private static Color Teal => ThemePalette.Primary;

    internal static FlowLayoutPanel Card(string title, string detail, int width = 330)
    {
        var card = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(width, 0),
            Tag = width,
            Padding = new Padding(14),
            Margin = new Padding(0, 0, 12, 12),
            BackColor = Color.White
        };
        card.Controls.Add(new Label { Text = title, AutoSize = true, ForeColor = Ink, Font = new Font("Segoe UI", 13, FontStyle.Bold), Margin = new Padding(0, 0, 0, 4) });
        card.Controls.Add(new Label { Text = detail, AutoSize = true, MaximumSize = new Size(width - 28, 0), ForeColor = Muted, Margin = new Padding(0, 0, 0, 6) });
        return card;
    }

    internal static void Field(FlowLayoutPanel panel, string name, Control input, int width = 294)
    {
        panel.Controls.Add(new Label
        {
            Text = name,
            AutoSize = true,
            ForeColor = Ink,
            Font = new Font("Segoe UI", 9, FontStyle.Bold),
            Margin = new Padding(0, 5, 0, 4)
        });
        input.AccessibleName = name; input.TabIndex = panel.Controls.Count;
        input.Tag = width; input.Width = width; input.Margin = new Padding(0, 0, 0, 4);
        panel.Controls.Add(input);
    }

    internal static FlowLayoutPanel Row(int bodyWidth)
        => new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Tag = "row", MaximumSize = new Size(Math.Max(320, bodyWidth - 60), 0), Margin = Padding.Empty };

    internal static void Primary(FlowLayoutPanel panel, Button button)
    {
        button.BackColor = Teal; button.ForeColor = Color.White;
        button.FlatAppearance.MouseOverBackColor = ThemePalette.Selected; button.FlatAppearance.MouseDownBackColor = Color.FromArgb(19, 59, 126);
        button.TextAlign = ContentAlignment.MiddleCenter; button.Padding = Padding.Empty;
        panel.Controls.Add(button);
    }
}
