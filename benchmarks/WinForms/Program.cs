using System.Diagnostics;
using BusinessLite.Spike;

namespace BusinessLite.WinFormsSpike;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--smoke")) return Benchmark.Run("WinForms", args);
        var clock = Stopwatch.StartNew();
        int size = args.Contains("--small") ? 500 : 50000;
        using var store = new Store(Benchmark.Fixture("WinForms", size), size);
        if (args.Contains("--prepare")) return 0;
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var probe = UiProbe.FromArgs(args, "WinForms", size);
        Application.Run(CreateWindow(store, clock, probe));
        return probe?.ExitCode ?? 0;
    }

    private static Form CreateWindow(Store store, Stopwatch startup, UiProbe? probe = null)
    {
        var form = new Form { Text = "BusinessLite WinForms Spike", Width = 1024, Height = 768 };
        var search = new TextBox { Dock = DockStyle.Top, PlaceholderText = "Search / barcode" };
        var products = new ListBox { Dock = DockStyle.Fill };
        var cart = new ListBox { Dock = DockStyle.Fill };
        var items = new List<Product>();
        var add = new Button { Text = "Add selected", Dock = DockStyle.Bottom, Height = 40 };
        var pay = new Button { Text = "Post test bill", Dock = DockStyle.Bottom, Height = 40 };
        var second = new Button { Text = "Open second window", Dock = DockStyle.Bottom, Height = 40 };
        var status = new Label { Dock = DockStyle.Bottom, Height = 35 };
        var left = new Panel { Dock = DockStyle.Fill };
        left.Controls.Add(products); left.Controls.Add(add); left.Controls.Add(search);
        var right = new Panel { Dock = DockStyle.Fill };
        right.Controls.Add(cart); right.Controls.Add(pay); right.Controls.Add(second); right.Controls.Add(status);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 61));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 39));
        layout.Controls.Add(left, 0, 0); layout.Controls.Add(right, 1, 0); form.Controls.Add(layout);
        void Search()
        {
            var clock = Stopwatch.StartNew();
            products.DataSource = store.Search(search.Text);
            if (probe is null) Benchmark.Snapshot("WinForms", "search-bind", clock);
        }
        search.TextChanged += (_, _) => Search();
        add.Click += (_, _) => { if (products.SelectedItem is Product p) { items.Add(p); cart.Items.Add(p); } };
        pay.Click += (_, _) =>
        {
            try
            {
                var clock = Stopwatch.StartNew();
                long id = store.Checkout(items);
                if (probe is null) Benchmark.Snapshot("WinForms", "checkout", clock);
                items.Clear(); cart.Items.Clear(); status.Text = $"Test bill {id} posted";
            }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        second.Click += (_, _) => CreateWindow(store, Stopwatch.StartNew()).Show(form);
        form.Shown += async (_, _) =>
        {
            Search();
            search.Focus();
            if (probe is null)
            {
                Benchmark.Snapshot("WinForms", "shown", startup);
                return;
            }
            Form? child = null;
            await probe.RunAsync(store, startup,
                () => form.IsHandleCreated && form.Visible,
                () =>
                {
                    child = CreateWindow(store, Stopwatch.StartNew());
                    child.Show(form);
                    return child.IsHandleCreated && child.Visible;
                },
                query => { search.Text = query; return products.Items.Count; },
                () =>
                {
                    for (int i = 0; i < 20; i++)
                    {
                        products.SelectedIndex = i;
                        add.PerformClick();
                    }
                    if (cart.Items.Count != 20) throw new InvalidOperationException("Cart binding failed.");
                    pay.PerformClick();
                    return cart.Items.Count == 0;
                });
            child?.Close();
            form.Close();
        };
        return form;
    }
}
