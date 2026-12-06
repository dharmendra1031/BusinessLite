namespace BusinessLite.WinForms;

// Native resize calculations only; no navigation, authentication or persistence.
internal static class NativeLayout
{
    // Adjust only the current layout; never rebuild a page or discard entered values on resize.
    private static int Px(int value, int dpi) => (int)Math.Round(value * dpi / 96.0);

    internal static void FitWorkArea(Form window)
    {
        var area = Screen.FromControl(window).WorkingArea;
        window.MinimumSize = new Size(Math.Min(Px(640, window.DeviceDpi), area.Width), Math.Min(Px(460, window.DeviceDpi), area.Height));
        window.Size = new Size(Math.Min(window.Width, area.Width), Math.Min(window.Height, area.Height));
        window.Location = new Point(Math.Clamp(window.Left, area.Left, Math.Max(area.Left, area.Right - window.Width)),
            Math.Clamp(window.Top, area.Top, Math.Max(area.Top, area.Bottom - window.Height)));
    }

    internal static void FitPage(Panel body, TableLayoutPanel contentHost, FlowLayoutPanel footer,
        Label status, DataGridView productGrid, bool workspaceOpen, int dpi, ref bool fitting)
    {
        if (fitting || body.Controls.Count != 1 || body.Controls[0] is not FlowLayoutPanel page || body.ClientSize.Width < 100) return;
        fitting = true;
        try
        {
            page.SuspendLayout();
            int loginInset = workspaceOpen ? Px(20, dpi) : Math.Max(Px(20, dpi), (body.ClientSize.Width - Px(460, dpi)) / 2);
            page.Padding = new Padding(loginInset, Px(workspaceOpen ? 20 : 36, dpi), Px(20, dpi), Px(20, dpi));
            int available = Math.Max(Px(180, dpi), body.ClientSize.Width - loginInset - Px(36, dpi));
            FitChildren(page, available, dpi);
            if (productGrid.Parent is not null) productGrid.Height = Math.Max(Px(180, dpi), body.ClientSize.Height - Px(195, dpi));
            if (footer.Visible) FitFooter(contentHost, footer, status, dpi);
        }
        finally { page.ResumeLayout(true); fitting = false; }
    }

    // Footer size is reserved explicitly instead of relying on the table AutoSize row
    // to infer a height from a nested wrapping, auto-sized flow panel.
    private static void FitFooter(TableLayoutPanel contentHost, FlowLayoutPanel footer, Label status, int dpi)
    {
        if (footer.Controls.Count != 2 || footer.Controls[0] is not FlowLayoutPanel row) return;
        int available = Math.Max(1, contentHost.ClientSize.Width - footer.Padding.Horizontal - 4);
        int rowHeight = 0, lineHeight = 0, occupied = 0;
        row.SuspendLayout();
        try
        {
            row.Width = available;
            foreach (Button button in row.Controls.OfType<Button>())
            {
                button.Width = Math.Min(Px(190, dpi), Math.Max(1, available - button.Margin.Horizontal));
                int width = button.Width + button.Margin.Horizontal;
                int height = button.Height + button.Margin.Vertical;
                if (occupied > 0 && occupied + width > available)
                {
                    rowHeight += lineHeight; occupied = 0; lineHeight = 0;
                }
                occupied += width; lineHeight = Math.Max(lineHeight, height);
            }
            row.Height = rowHeight + lineHeight;
            status.MaximumSize = new Size(available, 0);
            int statusHeight = string.IsNullOrEmpty(status.Text) ? 0 : status.GetPreferredSize(new Size(available, 0)).Height + status.Margin.Vertical;
            contentHost.RowStyles[1].Height = footer.Padding.Vertical + row.Height + statusHeight + 6;
        }
        finally { row.ResumeLayout(true); }
        footer.PerformLayout();
        contentHost.PerformLayout();
    }

    private static void FitChildren(FlowLayoutPanel parent, int available, int dpi)
    {
        foreach (Control child in parent.Controls)
        {
            if (child is FlowLayoutPanel group)
            {
                if (group.Tag is int preferred)
                {
                    int width = Math.Min(Px(preferred, dpi), Math.Max(Px(180, dpi), available - group.Margin.Horizontal));
                    group.MinimumSize = Size.Empty; group.MaximumSize = new Size(width, 0);
                    group.MinimumSize = new Size(width, 0);
                    FitChildren(group, Math.Max(Px(140, dpi), width - group.Padding.Horizontal), dpi);
                }
                else
                {
                    group.MaximumSize = new Size(Math.Max(Px(140, dpi), available - group.Margin.Horizontal), 0);
                    FitChildren(group, Math.Max(Px(140, dpi), available - group.Margin.Horizontal - group.Padding.Horizontal), dpi);
                }
            }
            else if (child is Label label)
                label.MaximumSize = new Size(Math.Max(Px(120, dpi), available - child.Margin.Horizontal), 0);
            else if (child.Tag is int requested)
                child.Width = Math.Min(Px(requested, dpi), Math.Max(Px(120, dpi), available - child.Margin.Horizontal));
        }
    }
}
