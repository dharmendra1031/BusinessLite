using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Products;

internal static partial class ProductRepository
{
    // Resolve the selected path inside the product transaction. A new name is
    // created only beneath the explicitly supplied parent; never move a node.
    private static long? ResolveCategoryPath(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, IReadOnlyList<string>? path)
    {
        if (path is null || path.Count == 0) return null;
        if (path.Count > 3) throw new ArgumentException("Choose at most three category levels.");
        var names = path.Select(n => (n ?? "").Trim()).ToArray();
        int count = names.Length;
        while (count > 0 && names[count - 1].Length == 0) count--;
        if (names.Take(count).Any(n => n.Length is < 1 or > 200))
            throw new ArgumentException("Enter the parent category first. Category names must be 1–200 characters.");
        long? parent = null;
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        for (int i = 0; i < count; i++)
        {
            string name = names[i];
            string key = name.ToUpperInvariant();
            cmd.Parameters.Clear();
            cmd.CommandText = """
                SELECT Id,ParentId,Active FROM Categories WHERE BusinessId=$b AND NameKey=$key;
                """;
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$key", key);
            long? existing = null;
            using (var row = cmd.ExecuteReader())
            {
                if (row.Read())
                {
                    long? actualParent = row.IsDBNull(1) ? null : row.GetInt64(1);
                    if (row.GetInt64(2) != 1 || actualParent != parent)
                        throw new ArgumentException("Category name already exists under another parent or is inactive. Choose a different name.");
                    existing = row.GetInt64(0);
                }
            }
            if (existing.HasValue)
            {
                parent = existing;
                continue;
            }
            cmd.CommandText = """
                INSERT INTO Categories(BusinessId,Name,NameKey,ParentId)
                VALUES($b,$name,$key,$parent) RETURNING Id;
                """;
            cmd.Parameters.AddWithValue("$name", name);
            cmd.Parameters.AddWithValue("$parent", (object?)parent ?? DBNull.Value);
            parent = Convert.ToInt64(cmd.ExecuteScalar());
            cmd.Parameters.Clear();
            cmd.CommandText = """
                INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
                VALUES($b,$actor,'CreateCategory','Category',$now,$summary);
                """;
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$actor", scope.OwnerId);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$summary", "Category #" + parent);
            cmd.ExecuteNonQuery();
        }
        return parent;
    }
}
