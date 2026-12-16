using System.Globalization;
using System.IO;

namespace BusinessLite.Wpf;

// Device-local UI shortcuts only. Never authorizes a sale or resolves product
// identity outside the current database, business and location query.
internal sealed class PosFavouriteStore
{
    private readonly string path;
    private HashSet<long> ids = [];

    internal PosFavouriteStore(string databasePath, long businessId, long locationId)
    {
        path = databasePath + ".favourites-" + businessId.ToString(CultureInfo.InvariantCulture) +
            "-" + locationId.ToString(CultureInfo.InvariantCulture) + ".txt";
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 4096) return;
            foreach (string line in File.ReadLines(path))
                if (long.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out long id) && id > 0 && ids.Count < 100)
                    ids.Add(id);
        }
        catch (IOException) { ids.Clear(); }
        catch (UnauthorizedAccessException) { ids.Clear(); }
    }

    internal bool Contains(long id) => ids.Contains(id);
    internal long[] Snapshot() => ids.OrderBy(id => id).ToArray();

    internal bool TryToggle(long id)
    {
        if (id <= 0) return false;
        var next = new HashSet<long>(ids);
        if (!next.Remove(id))
        {
            if (next.Count >= 100) return false;
            next.Add(id);
        }
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllLines(temp, next.OrderBy(x => x).Select(x => x.ToString(CultureInfo.InvariantCulture)));
            File.Move(temp, path, overwrite: true);
            ids = next;
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        finally
        {
            try { File.Delete(temp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
