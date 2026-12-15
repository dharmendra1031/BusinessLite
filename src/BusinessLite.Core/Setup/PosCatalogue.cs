using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

internal sealed record PosCategoryTile(long Id, string Name, byte[]? Photo);
internal sealed record PosCatalogueItem(StagedProduct Product, byte[]? Photo);
internal sealed record PosCataloguePage(long? ParentId, string Path, IReadOnlyList<PosCategoryTile> Categories,
    IReadOnlyList<PosCatalogueItem> Items, bool MoreCategories, bool MoreProducts);

public sealed partial class OwnerPreviewSession
{
    internal PosCataloguePage ReadPosCatalogue(long businessId, long locationId, long? categoryId,
        string search, int categoryOffset, int productOffset)
    {
        if (categoryId < 0 || categoryOffset < 0 || productOffset < 0)
            throw new ArgumentException("Invalid catalogue page.");
        string key = (search ?? "").Trim().ToUpperInvariant();
        if (key.Length > 300) throw new ArgumentException("Search is too long.");
        string exact = BarcodeNormalizer.TryCanonicalGtin(key) ?? key;
        string prefix = key.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%";
        return ExecuteCatalogueTransaction(businessId, locationId, null, false, (db, tx, scope) =>
        {
            var rows = ReadCategories(db, tx, scope);
            var chosen = categoryId is > 0
                ? rows.SingleOrDefault(r => r.Id == categoryId && r.Active)
                    ?? throw new ArgumentException("Category unavailable in this shop.")
                : null;
            // A name or exact code search is always shop-wide. Category clicks
            // clear the search and browse the chosen category and descendants.
            var children = categoryId == 0 ? Array.Empty<CategoryMasterRow>() :
                rows.Where(r => r.Active && r.ParentId == categoryId).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(r => r.Id).Skip(categoryOffset).Take(7).ToArray();
            var products = ProductRepository.Search(db, tx, scope, key, exact, prefix, 25,
                key.Length == 0 ? categoryId : null, productOffset);
            var categoryPage = children.Take(6).ToArray();
            var productPage = products.Take(24).ToArray();
            var categoryPhotos = ReadPosPhotos(db, tx, scope.BusinessId, MasterImageKind.Category, categoryPage.Select(r => r.Id).ToArray());
            var productPhotos = ReadPosPhotos(db, tx, scope.BusinessId, MasterImageKind.Product, productPage.Select(r => r.Id).ToArray());
            return new PosCataloguePage(chosen?.ParentId, chosen?.Path ?? "",
                categoryPage.Select(r => new PosCategoryTile(r.Id, r.Name, categoryPhotos.GetValueOrDefault(r.Id))).ToArray(),
                productPage.Select(r => new PosCatalogueItem(r, productPhotos.GetValueOrDefault(r.Id))).ToArray(),
                children.Length > 6, products.Count > 24);
        });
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
