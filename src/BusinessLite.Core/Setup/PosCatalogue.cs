using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

internal sealed record PosCategoryTile(long Id, string Name, byte[]? Photo);
internal sealed record PosCategoryChoice(long Id, long? ParentId, string Name, int Depth);
internal sealed record PosCatalogueItem(StagedProduct Product, byte[]? Photo);
internal sealed record PosCataloguePage(long? ParentId, string Path, IReadOnlyList<PosCategoryTile> Categories,
    IReadOnlyList<PosCatalogueItem> Items, bool MoreCategories, bool MoreProducts,
    IReadOnlyList<PosCategoryChoice> Hierarchy, IReadOnlyList<string> Brands);

public sealed partial class OwnerPreviewSession
{
    internal PosCataloguePage ReadPosCatalogue(long businessId, long locationId, long? categoryId,
        string search, int categoryOffset, int productOffset, string? brand = null, bool popular = false,
        IReadOnlyList<long>? favouriteIds = null)
    {
        if (categoryId < 0 || categoryOffset < 0 || productOffset < 0)
            throw new ArgumentException("Invalid catalogue page.");
        if (brand?.Length > 200) throw new ArgumentException("Brand name is too long.");
        string key = (search ?? "").Trim().ToUpperInvariant();
        if (key.Length > 300) throw new ArgumentException("Search is too long.");
        string exact = BarcodeNormalizer.TryCanonicalGtin(key) ?? key;
        string prefix = key.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%";
        return ExecuteCatalogueTransaction(businessId, locationId, null, false, (db, tx, scope) =>
        {
            var rows = ReadCategories(db, tx, scope, includeProductCounts: false);
            var chosen = categoryId is > 0
                ? rows.SingleOrDefault(r => r.Id == categoryId && r.Active)
                    ?? throw new ArgumentException("Category unavailable in this shop.")
                : null;
            // A name or exact code search is always shop-wide. Category clicks
            // clear the search and browse the chosen category and descendants.
            var children = categoryId == 0 ? Array.Empty<CategoryMasterRow>() :
                rows.Where(r => r.Active && r.ParentId == categoryId).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(r => r.Id).Skip(categoryOffset).Take(7).ToArray();
            string? since = popular && key.Length == 0 && categoryId is null && brand is null
                ? BusinessDate.FromUtc(DateTime.UtcNow, BusinessDate.ReadTimeZone(db, tx, scope.BusinessId))
                    .AddDays(-29).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
                : null;
            var products = ProductRepository.Search(db, tx, scope, key, exact, prefix, 25,
                key.Length == 0 ? categoryId : null, productOffset, key.Length == 0 ? brand : null,
                smartSearch: true, popularSince: since, favouriteIds: key.Length == 0 ? favouriteIds : null);
            var categoryPage = children.Take(6).ToArray();
            var productPage = products.Take(24).ToArray();
            var categoryPhotos = ReadPosPhotos(db, tx, scope.BusinessId, MasterImageKind.Category, categoryPage.Select(r => r.Id).ToArray());
            var productPhotos = ReadPosPhotos(db, tx, scope.BusinessId, MasterImageKind.Product, productPage.Select(r => r.Id).ToArray());
            return new PosCataloguePage(chosen?.ParentId, chosen?.Path ?? "",
                categoryPage.Select(r => new PosCategoryTile(r.Id, r.Name, categoryPhotos.GetValueOrDefault(r.Id))).ToArray(),
                productPage.Select(r => new PosCatalogueItem(r, productPhotos.GetValueOrDefault(r.Id))).ToArray(),
                children.Length > 6, products.Count > 24,
                rows.Where(r => r.Active).Select(r => new PosCategoryChoice(r.Id, r.ParentId, r.Name, r.Depth)).ToArray(),
                ReadPosBrands(db, tx, scope.BusinessId, categoryId));
        });
    }

    private static IReadOnlyList<string> ReadPosBrands(SqliteConnection db, SqliteTransaction tx, long businessId, long? categoryId)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            WITH RECURSIVE tree(Id,Depth) AS (
                SELECT Id,1 FROM Categories WHERE BusinessId=$b AND Id=$category AND Active=1
                UNION ALL
                SELECT c.Id,t.Depth+1 FROM Categories c JOIN tree t ON c.ParentId=t.Id
                WHERE c.BusinessId=$b AND c.Active=1 AND t.Depth<3
            )
            SELECT DISTINCT COALESCE(p.Brand,'') COLLATE NOCASE AS Brand
            FROM BusinessProducts bp JOIN Products p ON p.Id=bp.ProductId
            JOIN Units u ON u.Id=p.BaseUnitId
            WHERE bp.BusinessId=$b AND bp.Active=1 AND p.Active=1 AND u.Active=1
                AND ($category IS NULL OR ($category=0 AND bp.CategoryId IS NULL) OR bp.CategoryId IN (SELECT Id FROM tree))
            ORDER BY Brand COLLATE NOCASE;
            """;
        cmd.Parameters.AddWithValue("$b", businessId);
        cmd.Parameters.AddWithValue("$category", (object?)categoryId ?? DBNull.Value);
        var brands = new List<string>();
        using var row = cmd.ExecuteReader();
        while (row.Read()) brands.Add(row.GetString(0));
        return brands.AsReadOnly();
    }

    private static Dictionary<long, byte[]> ReadPosPhotos(SqliteConnection db, SqliteTransaction tx,
        long businessId, MasterImageKind kind, long[] ids)
    {
        var photos = new Dictionary<long, byte[]>();
        if (ids.Length == 0 || !MasterImageSchemaMigration.IsAvailable(db, tx)) return photos;
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var names = ids.Select((_, i) => "$id" + i).ToArray();
        cmd.CommandText = "SELECT TargetId,Content FROM MasterImages WHERE BusinessId=$b AND Kind=$kind AND TargetId IN (" +
            string.Join(",", names) + ");";
        cmd.Parameters.AddWithValue("$b", businessId);
        cmd.Parameters.AddWithValue("$kind", kind.ToString());
        for (int i = 0; i < ids.Length; i++) cmd.Parameters.AddWithValue(names[i], ids[i]);
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) photos.Add(reader.GetInt64(0), (byte[])reader.GetValue(1));
        return photos;
    }
}
