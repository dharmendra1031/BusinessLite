using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

internal sealed record CategoryMasterRow(long Id, long? ParentId, string Name, bool Active,
    int Depth, string Path, long ProductCount);

public sealed partial class OwnerPreviewSession
{
    internal IReadOnlyList<CategoryMasterRow> ReadCategoryMaster(long businessId, long locationId)
        => ExecuteCatalogueTransaction(businessId, locationId, null, false, (db, tx, scope) => ReadCategories(db, tx, scope));

    private static IReadOnlyList<CategoryMasterRow> ReadCategories(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope,
        bool includeProductCounts = true)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            WITH RECURSIVE tree(Id,ParentId,Name,Active,Depth,Path) AS (
                SELECT Id,ParentId,Name,Active,1,Name FROM Categories WHERE BusinessId=$b AND ParentId IS NULL
                UNION ALL
                SELECT c.Id,c.ParentId,c.Name,c.Active,t.Depth+1,t.Path || ' / ' || c.Name
                FROM Categories c JOIN tree t ON c.ParentId=t.Id
                WHERE c.BusinessId=$b AND t.Depth<3
            ), counts AS (
                SELECT CategoryId,COUNT(*) AS N FROM BusinessProducts WHERE BusinessId=$b AND Active=1
                GROUP BY CategoryId
            )
            SELECT t.Id,t.ParentId,t.Name,t.Active,t.Depth,t.Path,COALESCE(n.N,0)
            FROM tree t LEFT JOIN counts n ON n.CategoryId=t.Id ORDER BY t.Path,t.Id;
            """;
        // POS only needs hierarchy and labels. Avoid scanning all products to count
        // each category on every keystroke; master editing still needs exact counts.
        if (!includeProductCounts)
            cmd.CommandText = cmd.CommandText.Replace("COALESCE(n.N,0)", "0", StringComparison.Ordinal)
                .Replace("LEFT JOIN counts n ON n.CategoryId=t.Id", "", StringComparison.Ordinal);
        cmd.Parameters.AddWithValue("$b", scope.BusinessId);
        var rows = new List<CategoryMasterRow>();
        using (var reader = cmd.ExecuteReader())
            while (reader.Read())
                rows.Add(new(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt64(1),
                    reader.GetString(2), reader.GetInt64(3) == 1, reader.GetInt32(4), reader.GetString(5), reader.GetInt64(6)));
        cmd.CommandText = "SELECT COUNT(*) FROM Categories WHERE BusinessId=$b;";
        if (Convert.ToInt64(cmd.ExecuteScalar()) != rows.Count)
            throw new InvalidOperationException("Invalid category hierarchy. Contact support.");
        return rows.AsReadOnly();
    }

    internal long SaveCategoryMaster(long businessId, long locationId, long settingsRevision,
        CategoryMasterRow? expected, long? parentId, string name, bool active)
    {
        name = (name ?? "").Trim();
        if (name.Length is < 1 or > 200) throw new ArgumentException("Enter a category name (1–200 characters).");
        return ExecuteCatalogueTransaction(businessId, locationId, settingsRevision, true, (db, tx, scope) =>
        {
            var rows = ReadCategories(db, tx, scope);
            var parent = parentId.HasValue
                ? rows.SingleOrDefault(r => r.Id == parentId.Value) ?? throw new ArgumentException("Choose a parent in this shop.")
                : null;
            if (parent is not null && (parent.Depth >= 3 || (active && !parent.Active)))
                throw new ArgumentException("Choose an active parent within three category levels.");
            if (expected is not null)
            {
                var current = rows.SingleOrDefault(r => r.Id == expected.Id);
                if (current is null || current.Name != expected.Name || current.Active != expected.Active ||
                    current.ParentId != expected.ParentId || parentId != expected.ParentId)
                    throw new InvalidOperationException("Category changed. Refresh before saving. Moving categories is not supported.");
                if (!active && (current.ProductCount > 0 || rows.Any(r => r.ParentId == current.Id && r.Active)))
                    throw new ArgumentException("This category has active products or subcategories. Reassign them first.");
            }
            else if (!active)
                throw new ArgumentException("A new category must be active.");
            string key = name.ToUpperInvariant();
            if (rows.Any(r => r.Id != expected?.Id && r.Name.ToUpperInvariant() == key))
                throw new ArgumentException("This category name already exists in this shop.");
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = expected is null
                ? "INSERT INTO Categories(BusinessId,Name,NameKey,ParentId,Active) VALUES($b,$name,$key,$parent,1) RETURNING Id;"
                : "UPDATE Categories SET Name=$name,NameKey=$key,Active=$active WHERE BusinessId=$b AND Id=$id RETURNING Id;";
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$name", name);
            cmd.Parameters.AddWithValue("$key", key);
            if (expected is null) cmd.Parameters.AddWithValue("$parent", (object?)parentId ?? DBNull.Value);
            else
            {
                cmd.Parameters.AddWithValue("$active", active ? 1 : 0);
                cmd.Parameters.AddWithValue("$id", expected.Id);
            }
            long id = Convert.ToInt64(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Category unavailable."));
            cmd.Parameters.Clear();
            cmd.CommandText = """
                INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
                VALUES($b,$actor,$action,'Category',$now,$summary);
                """;
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$actor", scope.OwnerId);
            cmd.Parameters.AddWithValue("$action", expected is null ? "CreateCategory" : "EditCategory");
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$summary", "Category #" + id + " " + (active ? "active" : "inactive"));
            cmd.ExecuteNonQuery();
            return id;
        }, allowOperationalWrite: true);
    }
}
