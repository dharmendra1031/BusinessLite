using System.Diagnostics;
using System.Text.Json;

namespace BusinessLite.Spike;

// Disposable UI smoke, not production billing or physical hardware acceptance.
public sealed class UiProbe
{
    private readonly string output;
    private readonly string framework;
    private readonly int size;
    public int ExitCode { get; private set; } = 1;

    private UiProbe(string output, string framework, int size)
    {
        this.output = output;
        this.framework = framework;
        this.size = size;
    }

    public static UiProbe? FromArgs(string[] args, string framework, int size)
    {
        int index = Array.IndexOf(args, "--ui-test");
        return index < 0 ? null : new UiProbe(args[index + 1], framework, size);
    }

    public async Task RunAsync(Store store, Stopwatch startup, Func<bool> mainVisible,
        Func<bool> openSecondWindow, Func<string, int> search, Func<bool> checkout)
    {
        try
        {
            await Task.Yield();
            Require(mainVisible(), "Main native window not visible");
            double startupMs = startup.Elapsed.TotalMilliseconds;
            File.WriteAllText(output + ".ready", "ready");

            // Sample after the UI has settled. CPU is percent of one logical core,
            // also report normalized percentage of all logical processors.
            await Task.Delay(1000);
            using var process = Process.GetCurrentProcess();
            process.Refresh();
            var initialCpu = process.TotalProcessorTime;
            var idleClock = Stopwatch.StartNew();
            await Task.Delay(3000);
            process.Refresh();
            double idleCpuOneCore = (process.TotalProcessorTime - initialCpu).TotalMilliseconds
                / idleClock.Elapsed.TotalMilliseconds * 100;
            long idlePrivate = process.PrivateMemorySize64;
            long idleWorking = process.WorkingSet64;
            Require(openSecondWindow(), "Second native window not visible");
            await Task.Delay(250);
            process.Refresh();
            long twoWindowPrivate = process.PrivateMemorySize64;
            long peakSamplePrivate = Math.Max(idlePrivate, twoWindowPrivate);
            long before = store.Count("Invoice");
            long stock = store.Stock(1);
            var barcode = new List<double>();
            var prefix = new List<double>();
            var bill = new List<double>();
            for (int i = 0; i < 100; i++)
            {
                var clock = Stopwatch.StartNew();
                Require(search($"LOCAL{(i + 1):D8}") == 1, "Barcode binding");
                barcode.Add(clock.Elapsed.TotalMilliseconds);
                clock.Restart();
                Require(search("product 000") == 50, "Prefix binding");
                prefix.Add(clock.Elapsed.TotalMilliseconds);
                clock.Restart();
                Require(checkout(), "Checkout action failed");
                bill.Add(clock.Elapsed.TotalMilliseconds);
                // Let the dispatcher process pending layout/messages between bills.
                await Task.Delay(1);
                process.Refresh();
                peakSamplePrivate = Math.Max(peakSamplePrivate, process.PrivateMemorySize64);
            }
            Require(store.Count("Invoice") == before + 100, "Invoice count");
            Require(store.Stock(1) == stock - 100 && store.InvalidInvoices() == 0, "Reconciliation");
            File.WriteAllText(output, JsonSerializer.Serialize(new
            {
                status = "PASS",
                framework,
                size,
                startupMs,
                idlePrivate,
                idleWorking,
                twoWindowPrivate,
                peakSamplePrivate,
                idleCpuOneCore,
                idleCpuMachine = idleCpuOneCore / Environment.ProcessorCount,
                barcode = Stats(barcode),
                prefix = Stats(prefix),
                cartAndCheckout = Stats(bill),
                checkouts = 100,
                note = "Native windows and programmatic control events; no physical scanner, rendered-frame timing, real 4GB or soak acceptance."
            }, new JsonSerializerOptions { WriteIndented = true }));
            ExitCode = 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(output, ex.ToString());
        }
    }

    private static object Stats(List<double> values)
    {
        values.Sort();
        return new { p50 = values[49], p95 = values[94], max = values[^1] };
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
