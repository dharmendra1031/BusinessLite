namespace BusinessLite.Core.Database;

// Cooperative single native host per database; multiple POS windows can still
// share that host. This is not an OS-wide barrier against arbitrary SQLite tools.
internal sealed class InstallationLease : IDisposable
{
    private readonly FileStream handle;
    private readonly bool maintenance;
    private readonly bool recovery;
    internal string DatabasePath { get; }
    internal string ReviewMarker => DatabasePath + ".restore-review";

    private InstallationLease(string path, bool maintenance, bool recovery = false)
    {
        DatabasePath = Path.GetFullPath(path);
        this.maintenance = maintenance;
        this.recovery = recovery;
        handle = new FileStream(DatabasePath + ".installation.lock", FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        try
        {
            if (File.Exists(ReviewMarker) != recovery)
                throw new InvalidOperationException("Restore recovery or reconciliation is pending.");
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal static InstallationLease OpenHost(string path) => new(path, false);
    internal static InstallationLease OpenMaintenance(string path) => new(path, true);

    internal static InstallationLease OpenRecovery(string path) => new(path, true, recovery: true);

    internal void RequireRecovery()
    {
        if (!recovery || handle.SafeFileHandle.IsClosed || handle.SafeFileHandle.IsInvalid || !File.Exists(ReviewMarker))
            throw new InvalidOperationException("Exclusive recovery lease and review marker required.");
    }

    internal void RequireReplacementReview()
    {
        if (!maintenance || recovery || handle.SafeFileHandle.IsClosed || handle.SafeFileHandle.IsInvalid ||
            !File.Exists(ReviewMarker))
            throw new InvalidOperationException("Active exclusive restore review required.");
    }

    internal void RequireMaintenance()
    {
        if (!maintenance || recovery || handle.SafeFileHandle.IsClosed || handle.SafeFileHandle.IsInvalid)
            throw new InvalidOperationException("Exclusive offline maintenance required.");
        if (File.Exists(ReviewMarker))
            throw new InvalidOperationException("Earlier restore requires reconciliation.");
    }

    public void Dispose() => handle.Dispose();
}
