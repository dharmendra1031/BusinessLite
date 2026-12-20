using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Products;

// Internal persistence boundary. The caller must supply an authorized scope
// and its existing transaction. This repository never opens or commits one.
internal static partial class ProductRepository
{
    internal static bool HasPostedTransactions(SqliteConnection db, SqliteTransaction tx, long businessId)
    {
        using var guard = db.CreateCommand(); guard.Transaction = tx;
        guard.CommandText = """
            SELECT EXISTS(SELECT 1 FROM Documents WHERE BusinessId=$b)
                OR EXISTS(SELECT 1 FROM Payments WHERE BusinessId=$b);
            """;
        guard.Parameters.AddWithValue("$b", businessId);
        return Convert.ToInt64(guard.ExecuteScalar()) != 0;
    }

    internal static long Create(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope,
        NewStagedProduct input, StandardUnit unit, string name, string? sku, string? barcode,
        IReadOnlyList<ValidatedAlternateUnit> alternateUnits)
    {
        long businessId = scope.BusinessId;
        CheckCodeAvailability(db, tx, businessId, sku, barcode);
        long? categoryId = ResolveCategoryPath(db, tx, scope, input.CategoryPath);
        long unitId = EnsureStandardUnit(db, tx, unit);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO Products(Name,BaseUnitId,Brand) VALUES($name,$unit,$brand) RETURNING Id;";
        cmd.Parameters.AddWithValue("$name", name); cmd.Parameters.AddWithValue("$unit", Convert.ToInt64(unitId));
        cmd.Parameters.AddWithValue("$brand", (object?)input.Brand ?? DBNull.Value);
        long productId = Convert.ToInt64(cmd.ExecuteScalar());
        cmd.Parameters.Clear();
        cmd.CommandText = """
            INSERT INTO BusinessProducts(BusinessId,ProductId,DisplayName,SearchKey,SkuKey,SellingPricePaise,TrackStock,CategoryId)
            VALUES($business,$product,$name,$key,$sku,$price,$track,$category) RETURNING Id;
            """;
        cmd.Parameters.AddWithValue("$business", businessId); cmd.Parameters.AddWithValue("$product", productId);
        cmd.Parameters.AddWithValue("$name", name); cmd.Parameters.AddWithValue("$key", name.ToUpperInvariant());
        cmd.Parameters.AddWithValue("$sku", (object?)sku ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$price", (object?)input.SellingPricePaise ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$track", input.TrackStock ? 1 : 0);
        cmd.Parameters.AddWithValue("$category", (object?)categoryId ?? DBNull.Value);
        long listingId = Convert.ToInt64(cmd.ExecuteScalar());
        cmd.Parameters.Clear();
        cmd.CommandText = """
            INSERT INTO ProductUnits(BusinessId,BusinessProductId,UnitId,Numerator,Denominator,IsBase)
            VALUES($business,$listing,$unit,1,1,1);
            """;
        cmd.Parameters.AddWithValue("$business", businessId); cmd.Parameters.AddWithValue("$listing", listingId);
        cmd.Parameters.AddWithValue("$unit", Convert.ToInt64(unitId)); cmd.ExecuteNonQuery();
        if (barcode is not null)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = """
                INSERT INTO ProductCodes(BusinessId,BusinessProductId,ProductUnitId,CodeKey)
                SELECT $business,$listing,Id,$code FROM ProductUnits
                WHERE BusinessId=$business AND BusinessProductId=$listing AND IsBase=1;
                """;
            cmd.Parameters.AddWithValue("$business", businessId);
            cmd.Parameters.AddWithValue("$listing", listingId);
            cmd.Parameters.AddWithValue("$code", barcode);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Base barcode could not be attached.");
        }
        InsertAlternates(db, tx, businessId, listingId, alternateUnits);

        WriteCatalogueAudit(db, tx, scope, "StageProduct", listingId);
        return listingId;
    }

    private static void InsertAlternates(SqliteConnection db, SqliteTransaction tx, long businessId,
        long listingId, IReadOnlyList<ValidatedAlternateUnit> alternateUnits)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        foreach (var alternate in alternateUnits)
        {
            long alternateId = EnsureStandardUnit(db, tx, alternate.Unit);
            cmd.Parameters.Clear();
            cmd.CommandText = """
                INSERT INTO ProductUnits(BusinessId,BusinessProductId,UnitId,Numerator,Denominator,IsBase)
                VALUES($business,$listing,$unit,$numerator,$denominator,0);
                """;
            cmd.Parameters.AddWithValue("$business", businessId);
            cmd.Parameters.AddWithValue("$listing", listingId);
            cmd.Parameters.AddWithValue("$unit", alternateId);
            cmd.Parameters.AddWithValue("$numerator", alternate.Numerator);
            cmd.Parameters.AddWithValue("$denominator", alternate.Denominator);
            cmd.ExecuteNonQuery();
        }
    }

    internal static long ChangeUnits(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope,
        long listingId, long expectedRevision, long? retireUnitId, IReadOnlyList<AlternateUnitDraft> additions)
    {
        var active = ReadUnits(db, tx, scope, listingId);
        var baseUnit = OwnerPreviewSession.StandardUnits.SingleOrDefault(u => u.Code == active[0].UnitCode
            && u.TicksPerUnit == active[0].TicksPerUnit)
            ?? throw new InvalidOperationException("Unsupported base unit definition.");
        var validated = ProductUnitConversion.Validate(baseUnit, additions, StagedUnitMaster.ReadAvailable(db, tx));
        if (retireUnitId.HasValue && !active.Any(u => u.Id == retireUnitId.Value && !u.IsBase))
            throw new ArgumentException("Select an active alternate unit of this product.");

        foreach (var unit in validated)
            if (active.Any(u => u.Id != retireUnitId && u.UnitCode == unit.Unit.Code &&
                u.Numerator == unit.Numerator && u.Denominator == unit.Denominator))
                throw new ArgumentException("This unit and conversion are already configured.");

        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE BusinessProducts SET Revision=Revision+1
            WHERE BusinessId=$business AND Id=$listing AND Active=1 AND Revision=$revision
            RETURNING Revision;
            """;
        cmd.Parameters.AddWithValue("$business", scope.BusinessId);
        cmd.Parameters.AddWithValue("$listing", listingId);
        cmd.Parameters.AddWithValue("$revision", expectedRevision);
        object? revision = cmd.ExecuteScalar();
        if (revision is null) throw new InvalidOperationException("Product unavailable or changed; reload.");

        if (retireUnitId.HasValue)
        {
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("$business", scope.BusinessId);
            cmd.Parameters.AddWithValue("$listing", listingId);
            cmd.Parameters.AddWithValue("$unit", retireUnitId.Value);
            cmd.CommandText = """
                UPDATE ProductUnits SET Active=0
                WHERE BusinessId=$business AND BusinessProductId=$listing AND Id=$unit
                  AND Active=1 AND IsBase=0
                  AND NOT EXISTS(SELECT 1 FROM ProductCodes
                    WHERE BusinessId=$business AND BusinessProductId=$listing AND ProductUnitId=$unit);
                """;
            if (cmd.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("Unit cannot retire while a barcode is attached.");
        }

        InsertAlternates(db, tx, scope.BusinessId, listingId, validated);
        WriteCatalogueAudit(db, tx, scope, "StageProductUnits", listingId);
        return Convert.ToInt64(revision);
    }

    private static long EnsureStandardUnit(SqliteConnection db, SqliteTransaction tx, StandardUnit unit)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO Units(Code,Name,Dimension,TicksPerUnit)
            VALUES($code,$name,$dimension,$ticks) ON CONFLICT(Code) DO NOTHING;
            """;
        cmd.Parameters.AddWithValue("$code", unit.Code);
        cmd.Parameters.AddWithValue("$name", unit.Name);
        cmd.Parameters.AddWithValue("$dimension", unit.Dimension);
        cmd.Parameters.AddWithValue("$ticks", unit.TicksPerUnit);
        cmd.ExecuteNonQuery();

        cmd.CommandText = """
            SELECT Id FROM Units
            WHERE Code=$code AND (Name=$name OR $dimension='Package')
                AND Dimension=$dimension AND TicksPerUnit=$ticks AND Active=1;
            """;
        return Convert.ToInt64(cmd.ExecuteScalar()
            ?? throw new InvalidOperationException("Standard unit definition conflicts with stored data."));
    }

    internal static IReadOnlyList<StagedProductUnit> ReadUnits(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, long listingId)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT u.Code,pu.Numerator,pu.Denominator,pu.IsBase,u.TicksPerUnit,pu.Id,
                CASE WHEN pu.IsBase=0 THEN pu.SellingPricePaise ELSE NULL END
            FROM ProductUnits pu
            JOIN Units u ON u.Id=pu.UnitId
            JOIN BusinessProducts bp ON bp.BusinessId=pu.BusinessId AND bp.Id=pu.BusinessProductId
            JOIN Products p ON p.Id=bp.ProductId
            WHERE pu.BusinessId=$business AND pu.BusinessProductId=$listing
                AND pu.Active=1 AND u.Active=1 AND bp.Active=1 AND p.Active=1
            ORDER BY pu.IsBase DESC,u.Code,pu.Numerator,pu.Denominator,pu.Id;
            """;
        cmd.Parameters.AddWithValue("$business", scope.BusinessId);
        cmd.Parameters.AddWithValue("$listing", listingId);
        var units = new List<StagedProductUnit>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            units.Add(new StagedProductUnit(reader.GetString(0), reader.GetInt64(1),
                reader.GetInt64(2), reader.GetInt64(3) == 1, reader.GetInt32(4), reader.GetInt64(5),
                reader.IsDBNull(6) ? null : reader.GetInt64(6)));
        }

        if (units.Count == 0 || !units[0].IsBase)
            throw new InvalidOperationException("Product or base unit unavailable in this business.");

        return units.AsReadOnly();
    }

    internal static IReadOnlyList<StagedProduct> Search(SqliteConnection db, SqliteTransaction tx,
        OwnerBusinessPreview scope, string key, string exactCode, string prefix, int limit,
        long? categoryId = null, int offset = 0, string? brand = null,
        bool smartSearch = false, string? popularSince = null, IReadOnlyList<long>? favouriteIds = null)
    {
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = """
            WITH RECURSIVE category_tree(Id,Depth) AS (
                SELECT Id,1 FROM Categories WHERE BusinessId=$b AND Id=$category AND Active=1
                UNION ALL
                SELECT c.Id,t.Depth+1 FROM Categories c JOIN category_tree t ON c.ParentId=t.Id
                WHERE c.BusinessId=$b AND c.Active=1 AND t.Depth<3
            ), popular AS MATERIALIZED (
                SELECT l.BusinessProductId,COUNT(DISTINCT d.Id) AS Bills
                FROM Documents d JOIN DocumentLines l ON l.BusinessId=d.BusinessId AND l.DocumentId=d.Id
                WHERE $since IS NOT NULL AND d.BusinessId=$b AND d.LocationId=$location
                    AND d.Type='Sale' AND d.State='Posted' AND d.BusinessDate >= $since
                GROUP BY l.BusinessProductId
            ), exact_ids AS MATERIALIZED (
                SELECT Id FROM BusinessProducts WHERE BusinessId=$b AND SkuKey=$key AND $key<>''
                UNION
                SELECT BusinessProductId FROM ProductCodes WHERE BusinessId=$b AND CodeKey=$code AND $key<>''
            ),
            exact_matches AS (
                SELECT bp.Id,bp.SearchKey,0 AS Priority,0 AS Bills
                FROM exact_ids x JOIN BusinessProducts bp ON bp.Id=x.Id AND bp.BusinessId=$b
                JOIN Products p ON p.Id=bp.ProductId JOIN Units u ON u.Id=p.BaseUnitId
                WHERE bp.Active=1 AND p.Active=1 AND u.Active=1
                    AND ($category IS NULL OR ($category=0 AND bp.CategoryId IS NULL) OR bp.CategoryId IN (SELECT Id FROM category_tree))
                    AND ($brand IS NULL OR COALESCE(p.Brand,'') COLLATE NOCASE=$brand)
                    AND (/*favourites*/ 1)
            ),
            name_matches AS (
                SELECT bp.Id,bp.SearchKey,CASE WHEN bp.SearchKey LIKE $prefix ESCAPE '!' THEN 1 ELSE 2 END AS Priority,
                    COALESCE(pop.Bills,0) AS Bills
                FROM BusinessProducts bp JOIN Products p ON p.Id=bp.ProductId
                JOIN Units u ON u.Id=p.BaseUnitId LEFT JOIN popular pop ON pop.BusinessProductId=bp.Id
                WHERE bp.BusinessId=$b AND bp.Active=1 AND p.Active=1 AND u.Active=1
                    AND ($category IS NULL OR ($category=0 AND bp.CategoryId IS NULL) OR bp.CategoryId IN (SELECT Id FROM category_tree))
                    AND ($brand IS NULL OR COALESCE(p.Brand,'') COLLATE NOCASE=$brand)
                    AND (/*favourites*/ 1)
                    AND ($key='' OR bp.SearchKey LIKE $prefix ESCAPE '!' OR (/*smart*/ 0))
                    AND bp.Id NOT IN (SELECT Id FROM exact_ids)
                ORDER BY Priority,Bills DESC,bp.SearchKey,bp.Id LIMIT $limit+$offset
            ),
            selected AS MATERIALIZED (
                SELECT * FROM exact_matches UNION ALL SELECT * FROM name_matches
                ORDER BY Priority,Bills DESC,SearchKey,Id LIMIT $limit OFFSET $offset
            ),
            first_codes AS MATERIALIZED (
                SELECT BusinessProductId,MIN(Id) AS CodeId
                FROM ProductCodes WHERE BusinessId=$b AND BusinessProductId IN (SELECT Id FROM selected)
                GROUP BY BusinessProductId
            )
            SELECT bp.Id,bp.DisplayName,u.Code,bp.SellingPricePaise,bp.TrackStock,bp.SkuKey,bp.Revision,pc.CodeKey,bp.CategoryId,p.Brand
            FROM selected s JOIN BusinessProducts bp ON bp.Id=s.Id AND bp.BusinessId=$b
            JOIN Products p ON p.Id=bp.ProductId JOIN Units u ON u.Id=p.BaseUnitId
            LEFT JOIN first_codes fc ON fc.BusinessProductId=bp.Id
            LEFT JOIN ProductCodes pc ON pc.Id=fc.CodeId AND pc.BusinessId=$b
            ORDER BY s.Priority,s.Bills DESC,s.SearchKey,s.Id;
            """;
        // Ordinary search/browse does not need sales popularity or a computed
        // relevance sort for an empty query. Let the existing shop/search index
        // return the requested page in display order without sorting all items.
        if (popularSince is null)
        {
            cmd.CommandText = cmd.CommandText.Replace("COALESCE(pop.Bills,0)", "0", StringComparison.Ordinal)
                .Replace("LEFT JOIN popular pop ON pop.BusinessProductId=bp.Id", "", StringComparison.Ordinal);
            if (key.Length == 0)
                cmd.CommandText = cmd.CommandText
                    .Replace("CASE WHEN bp.SearchKey LIKE $prefix ESCAPE '!' THEN 1 ELSE 2 END", "1", StringComparison.Ordinal)
                    .Replace("ORDER BY Priority,Bills DESC,bp.SearchKey,bp.Id LIMIT", "ORDER BY bp.SearchKey,bp.Id LIMIT", StringComparison.Ordinal);
        }
        cmd.Parameters.AddWithValue("$b", scope.BusinessId); cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$code", exactCode); cmd.Parameters.AddWithValue("$prefix", prefix); cmd.Parameters.AddWithValue("$limit", limit);
        cmd.Parameters.AddWithValue("$category", (object?)categoryId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$offset", offset);
        cmd.Parameters.AddWithValue("$brand", (object?)brand ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$location", scope.LocationId);
        cmd.Parameters.AddWithValue("$since", (object?)popularSince ?? DBNull.Value);
        if (favouriteIds is not null)
        {
            if (favouriteIds.Count > 100 || favouriteIds.Any(id => id <= 0))
                throw new ArgumentException("Invalid favourites list.");
            var ids = favouriteIds.Distinct().ToArray();
            var parameters = ids.Select((_, i) => "$fav" + i).ToArray();
            for (int i = 0; i < ids.Length; i++) cmd.Parameters.AddWithValue(parameters[i], ids[i]);
            cmd.CommandText = cmd.CommandText.Replace("/*favourites*/ 1",
                ids.Length == 0 ? "0" : "bp.Id IN (" + string.Join(",", parameters) + ")", StringComparison.Ordinal);
        }
        if (smartSearch && key.Length > 0)
            PosSearchTerms.Apply(cmd, key);
        var result = new List<StagedProduct>();
        using var row = cmd.ExecuteReader();
        while (row.Read()) result.Add(new StagedProduct(row.GetInt64(0), row.GetString(1), row.GetString(2),
            row.IsDBNull(3) ? null : row.GetInt64(3), row.GetInt64(4) == 1, row.IsDBNull(5) ? null : row.GetString(5), row.GetInt64(6), row.IsDBNull(7) ? null : row.GetString(7),
            row.IsDBNull(8) ? null : row.GetInt64(8), row.IsDBNull(9) ? null : row.GetString(9)));
        return result.AsReadOnly();
    }

    internal static long UpdatePrice(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope,
        long listingId, long expectedProductRevision, long? sellingPricePaise)
    {
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE BusinessProducts SET SellingPricePaise=$price,Revision=Revision+1
            WHERE BusinessId=$business AND Id=$id AND Active=1 AND Revision=$revision
            RETURNING Revision;
            """;
        cmd.Parameters.AddWithValue("$price", (object?)sellingPricePaise ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$business", scope.BusinessId); cmd.Parameters.AddWithValue("$id", listingId);
        cmd.Parameters.AddWithValue("$revision", expectedProductRevision);
        object? result = cmd.ExecuteScalar();
        if (result is null) throw new InvalidOperationException("Product unavailable or changed; reload.");
        WriteCatalogueAudit(db, tx, scope, "StageProductPrice", listingId);
        return Convert.ToInt64(result);
    }

    private static void CheckCodeAvailability(SqliteConnection db, SqliteTransaction tx, long businessId, string? sku, string? barcode)
    {
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$b", businessId);
        if (sku is not null)
        {
            cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM ProductCodes WHERE BusinessId=$b AND CodeKey IN ($raw,$canonical));";
            cmd.Parameters.AddWithValue("$raw", sku);
            cmd.Parameters.AddWithValue("$canonical", BarcodeNormalizer.TryCanonicalGtin(sku) ?? sku);
            if (Convert.ToInt64(cmd.ExecuteScalar()) != 0)
                throw new ArgumentException("SKU conflicts with an existing barcode.");
        }
        if (barcode is null) return;
        cmd.Parameters.Clear(); cmd.Parameters.AddWithValue("$b", businessId);
        // Check equivalent SKU spellings without scanning the catalogue.
        var candidates = new HashSet<string>(StringComparer.Ordinal) { barcode };
        if (BarcodeNormalizer.TryCanonicalGtin(barcode) == barcode)
            foreach (int length in new[] { 8, 12, 13 })
                if (barcode[..(14 - length)].All(c => c == '0')) candidates.Add(barcode[^length..]);
        var names = new List<string>(); int index = 0;
        foreach (string candidate in candidates)
        {
            string param = "$c" + index++; names.Add(param); cmd.Parameters.AddWithValue(param, candidate);
        }
        cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM BusinessProducts WHERE BusinessId=$b AND SkuKey IN (" +
            string.Join(",", names) + "));";
        if (Convert.ToInt64(cmd.ExecuteScalar()) != 0)
            throw new ArgumentException("Barcode conflicts with an existing SKU.");
        // Same-business barcode uniqueness is enforced by ProductCodes UNIQUE
        // within the caller's immediate transaction, including inactive listings.
    }

    private static void WriteCatalogueAudit(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope, string action, long listingId)
    {
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
            VALUES($b,$u,$action,'BusinessProduct',$now,$summary);
            """;
        cmd.Parameters.AddWithValue("$b", scope.BusinessId); cmd.Parameters.AddWithValue("$u", scope.OwnerId);
        cmd.Parameters.AddWithValue("$action", action); cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$summary", "Listing #" + listingId); cmd.ExecuteNonQuery();
    }
}
