using System.Diagnostics;
using System.Text.Json;

namespace BusinessLite.Spike;

public static class Benchmark
{
    public static string Fixture(string framework, int size)
    {
        var folder = Path.Combine(Path.GetTempPath(), "BusinessLite-Disposable-Spike", framework);
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, $"fixture-{size}.db");
    }

    public static int Run(string framework, string[] args)
    {
        // CI smoke uses a fresh, isolated fixture. UI launches use prepared fixtures.
        var output = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), framework + "-smoke.json");
        try
        {
            var results = new List<object>();
            foreach (int size in new[] { 500, 50000 })
            {
                var folder = Path.Combine(Path.GetTempPath(), "BusinessLite-Spike-" + Guid.NewGuid());
                Directory.CreateDirectory(folder);
                try
                {
                    using var store = new Store(Path.Combine(folder, "test.db"), size);
                    var cart = store.Search("product").Take(20).ToList();
                    Require(cart.Count == 20 && store.Count("Invoice") == 100000, "Seed");
                    long firstStock = store.Stock(cart[0].Id);
                    var barcode = new List<double>();
                    var search = new List<double>();
                    var checkout = new List<double>();
                    for (int i = 0; i < 100; i++)
                    {
                        var clock = Stopwatch.StartNew();
                        var exact = store.Search($"LOCAL{(i + 1):D8}");
                        barcode.Add(clock.Elapsed.TotalMilliseconds);
                        Require(exact.Count == 1 && exact[0].Id == i + 1, "Barcode");
                        clock.Restart();
                        var matches = store.Search("product 000");
                        search.Add(clock.Elapsed.TotalMilliseconds);
                        Require(matches.Count == 50, "Text search");
                        clock.Restart();
                        store.Checkout(cart);
                        checkout.Add(clock.Elapsed.TotalMilliseconds);
                    }
                    Require(store.Count("Invoice") == 100100 && store.Count("Line") == 102000, "Posting counts");
                    Require(store.Stock(cart[0].Id) == firstStock - 100 && store.InvalidInvoices() == 0, "Reconciliation");
                    long before = store.Count("Invoice"), stock = store.Stock(cart[0].Id);
                    try
                    {
                        store.Checkout(new[] { cart[0], cart[1] with { Price = 1 } });
                        throw new Exception("Invalid price accepted");
                    }
                    catch (InvalidOperationException) { }
                    Require(store.Count("Invoice") == before && store.Stock(cart[0].Id) == stock, "Rollback");
                    results.Add(new { size, barcode = Stats(barcode), search = Stats(search), checkout = Stats(checkout), status = "PASS" });
                }
                finally { Directory.Delete(folder, true); }
            }
            File.WriteAllText(output, JsonSerializer.Serialize(new { framework, environment = "synthetic database smoke, not UI or physical 4GB acceptance", results }, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(output, ex.ToString());
            return 1;
        }
    }

    public static void Snapshot(string framework, string operation, Stopwatch clock)
    {
        using var process = Process.GetCurrentProcess();
        var line = FormattableString.Invariant($"{DateTime.UtcNow:O},{framework},{operation},{clock.Elapsed.TotalMilliseconds:F3},{process.PrivateMemorySize64},{process.WorkingSet64}");
        File.AppendAllText(Path.Combine(Path.GetTempPath(), "BusinessLite-" + framework + "-ui.csv"), line + Environment.NewLine);
    }

    private static object Stats(List<double> values)
    {
        values.Sort();
        return new { p50 = values[49], p95 = values[94], max = values[^1] };
    }

    private static void Require(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
    }
}
