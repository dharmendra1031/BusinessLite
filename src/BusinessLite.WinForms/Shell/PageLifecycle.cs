namespace BusinessLite.WinForms;

// Reuse event-bound controls and dispose only temporary page layout.
internal static class PageLifecycle
{
    internal static void Clear(IEnumerable<Control> reusable, Panel body, FlowLayoutPanel footer,
        TableLayoutPanel contentHost, FlowLayoutPanel navigation)
    {
        foreach (var control in reusable) control.Parent?.Controls.Remove(control);
        DisposeChildren(body);
        DisposeChildren(footer);
        footer.Visible = false;
        contentHost.RowStyles[1].Height = 0;
        DisposeChildren(navigation);
    }

    private static void DisposeChildren(Control container)
    {
        foreach (Control old in container.Controls.Cast<Control>().ToArray()) old.Dispose();
    }
}
