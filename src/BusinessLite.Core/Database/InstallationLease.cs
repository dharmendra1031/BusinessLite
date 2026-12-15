namespace BusinessLite.Core.Database;

// Cooperative single native host per database; multiple POS windows can still
// share that host. This is not an OS-wide barrier against arbitrary SQLite tools.
internal sealed class InstallationLease : IDisposable
{
    private readonly FileStream handle;
    private readonly bool maintenance;
    internal string DatabasePath { get; }
    internal string ReviewMarker => DatabasePath + ".restore-review";

    private InstallationLease(string path, bool maintenance)
    {
        DatabasePath = Path.GetFullPath(path);
        this.maintenance = maintenance;
        handle = new FileStream(DatabasePath + ".installation.lock", FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        try
        {
            if (File.Exists(ReviewMarker))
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

    internal void RequireMaintenance()
    {
        if (!maintenance || handle.SafeFileHandle.IsClosed || handle.SafeFileHandle.IsInvalid)
            throw new InvalidOperationException("Exclusive offline maintenance required.");
        if (File.Exists(ReviewMarker))
            throw new InvalidOperationException("Earlier restore requires reconciliation.");
    }

    public void Dispose() => handle.Dispose();
}
