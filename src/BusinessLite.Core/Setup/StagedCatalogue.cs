using BusinessLite.Core.Database;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

public sealed record StandardUnit(string Code,string Name,string Dimension,int TicksPerUnit)
{
    public override string ToString() => Code+" — "+Name;
}
public sealed record NewStagedProduct(string Name,string BaseUnitCode,long? SellingPricePaise,
    bool TrackStock=false,string? Sku=null,string? Barcode=null);
public sealed record StagedProduct(long Id,string Name,string BaseUnitCode,long? SellingPricePaise,
    bool TrackStock,string? Sku,long Revision,string? Barcode=null);

public sealed partial class OwnerPreviewSession
{
    public static IReadOnlyList<StandardUnit> StandardUnits { get; } = Array.AsReadOnly(new StandardUnit[]
    {
        new("PCS","Piece","Count",1),new("CUP","Cup","Count",1),
        new("KG","Kilogram","Mass",1000),new("G","Gram","Mass",1),new("QTL","Quintal","Mass",1000),
        new("LTR","Litre","Volume",1000),new("ML","Millilitre","Volume",1),
        new("MTR","Metre","Length",1000),new("CM","Centimetre","Length",1),
        new("BAG","Bag","Package",1),new("BOX","Box","Package",1),
        new("PACK","Pack","Package",1),new("DOZEN","Dozen","Package",1)
    });

    // The current database and session identity are rechecked INSIDE the same
    // transaction. This entry point is only for incomplete installations/shops.
    private T Catalogue<T>(long businessId,long locationId,long? expectedSettingsRevision,bool write,
        Func<SqliteConnection,SqliteTransaction,OwnerBusinessPreview,T> action)
    {
        if(businessId<=0 || locationId<=0) throw new ArgumentOutOfRangeException(nameof(businessId));
        lock(gate)
        {
            if(IsExpired) { closed=true;throw new UnauthorizedAccessException("Owner preview expired."); }
            using var db=LocalDatabase.Open(path);
            using var tx=db.BeginTransaction(deferred:!write);
            var rows=OwnerAccess.ReadScopes(db,tx,ownerId,businessId,locationId,installationId,securityRevision);
            if(rows.Count!=1) { closed=true;throw new UnauthorizedAccessException("Catalogue access denied."); }
            var scope=rows[0];
            if(scope.InstallationSetupComplete || scope.BusinessSetupComplete)
                throw new InvalidOperationException("Staging is unavailable for completed setup.");
            if(expectedSettingsRevision.HasValue && scope.SettingsRevision!=expectedSettingsRevision.Value)
                throw new InvalidOperationException("Business settings changed; reload the workspace.");
            if(write)
            {
                using var guard=db.CreateCommand();guard.Transaction=tx;
                guard.CommandText="""
                    SELECT EXISTS(SELECT 1 FROM Documents WHERE BusinessId=$b)
                        OR EXISTS(SELECT 1 FROM Payments WHERE BusinessId=$b);
                    """;
                guard.Parameters.AddWithValue("$b",businessId);
                if(Convert.ToInt64(guard.ExecuteScalar())!=0)
                    throw new InvalidOperationException("Staging is unavailable after transactions exist.");
            }
            T result=action(db,tx,scope);
            tx.Commit();lastAccess=System.Diagnostics.Stopwatch.GetTimestamp();
            return result;
        }
    }

    public long CreateStagedProduct(long businessId,long locationId,long expectedSettingsRevision,NewStagedProduct input)
    {
        ArgumentNullException.ThrowIfNull(input);
        string name=(input.Name??"").Trim();
        if(name.Length is <1 or >300) throw new ArgumentException("Enter a product name (1–300 characters).");
        string unitCode=(input.BaseUnitCode??"").Trim().ToUpperInvariant();
        var unit=StandardUnits.SingleOrDefault(u=>u.Code==unitCode)
            ?? throw new ArgumentException("Select a standard base unit.");
        ValidatePrice(input.SellingPricePaise);
        string? sku=string.IsNullOrWhiteSpace(input.Sku)?null:input.Sku.Trim().ToUpperInvariant();
        if(sku?.Length>128) throw new ArgumentException("SKU is too long.");
        string? barcode=NormalizeBarcode(input.Barcode);
        return Catalogue(businessId,locationId,expectedSettingsRevision,true,(db,tx,scope)=>
        {
            if(input.TrackStock && !scope.Modules.HasFlag(ShopModules.Inventory))
                throw new ArgumentException("Inventory is disabled for this business.");
            CheckCodeAvailability(db,tx,businessId,sku,barcode);
            using var cmd=db.CreateCommand();cmd.Transaction=tx;
            cmd.CommandText="""
                INSERT INTO Units(Code,Name,Dimension,TicksPerUnit)
                VALUES($code,$name,$dimension,$ticks) ON CONFLICT(Code) DO NOTHING;
                """;
            cmd.Parameters.AddWithValue("$code",unit.Code);cmd.Parameters.AddWithValue("$name",unit.Name);
            cmd.Parameters.AddWithValue("$dimension",unit.Dimension);cmd.Parameters.AddWithValue("$ticks",unit.TicksPerUnit);
            cmd.ExecuteNonQuery();
            cmd.CommandText="SELECT Id FROM Units WHERE Code=$code AND Name=$name AND Dimension=$dimension AND TicksPerUnit=$ticks AND Active=1;";
            object? unitId=cmd.ExecuteScalar();
            if(unitId is null) throw new InvalidOperationException("Standard unit definition conflicts with stored data.");
            cmd.Parameters.Clear();
            cmd.CommandText="INSERT INTO Products(Name,BaseUnitId) VALUES($name,$unit) RETURNING Id;";
            cmd.Parameters.AddWithValue("$name",name);cmd.Parameters.AddWithValue("$unit",Convert.ToInt64(unitId));
            long productId=Convert.ToInt64(cmd.ExecuteScalar());
            cmd.Parameters.Clear();
            cmd.CommandText="""
                INSERT INTO BusinessProducts(BusinessId,ProductId,DisplayName,SearchKey,SkuKey,SellingPricePaise,TrackStock)
                VALUES($business,$product,$name,$key,$sku,$price,$track) RETURNING Id;
                """;
            cmd.Parameters.AddWithValue("$business",businessId);cmd.Parameters.AddWithValue("$product",productId);
            cmd.Parameters.AddWithValue("$name",name);cmd.Parameters.AddWithValue("$key",name.ToUpperInvariant());
            cmd.Parameters.AddWithValue("$sku",(object?)sku??DBNull.Value);
            cmd.Parameters.AddWithValue("$price",(object?)input.SellingPricePaise??DBNull.Value);
            cmd.Parameters.AddWithValue("$track",input.TrackStock?1:0);
            long listingId=Convert.ToInt64(cmd.ExecuteScalar());
            cmd.Parameters.Clear();
            cmd.CommandText="""
                INSERT INTO ProductUnits(BusinessId,BusinessProductId,UnitId,Numerator,Denominator,IsBase)
                VALUES($business,$listing,$unit,1,1,1);
                """;
            cmd.Parameters.AddWithValue("$business",businessId);cmd.Parameters.AddWithValue("$listing",listingId);
            cmd.Parameters.AddWithValue("$unit",Convert.ToInt64(unitId));cmd.ExecuteNonQuery();
            if(barcode is not null)
            {
                cmd.Parameters.Clear();
                cmd.CommandText="""
                    INSERT INTO ProductCodes(BusinessId,BusinessProductId,ProductUnitId,CodeKey)
                    SELECT $business,$listing,Id,$code FROM ProductUnits
                    WHERE BusinessId=$business AND BusinessProductId=$listing AND IsBase=1;
                    """;
                cmd.Parameters.AddWithValue("$business",businessId);
                cmd.Parameters.AddWithValue("$listing",listingId);
                cmd.Parameters.AddWithValue("$code",barcode);
                if(cmd.ExecuteNonQuery()!=1) throw new InvalidOperationException("Base barcode could not be attached.");
            }
            WriteCatalogueAudit(db,tx,scope,"StageProduct",listingId);
            return listingId;
        });
    }

    public IReadOnlyList<StagedProduct> SearchStagedProducts(long businessId,long locationId,string search="",int limit=100)
    {
        if(limit is <1 or >200) throw new ArgumentOutOfRangeException(nameof(limit));
        string key=(search??"").Trim().ToUpperInvariant();
        if(key.Length>300) throw new ArgumentException("Search is too long.");
        string? exactCode=TryCanonicalGtin(key)??key;
        string prefix=key.Replace("!","!!").Replace("%","!%").Replace("_","!_")+"%";
        return Catalogue<IReadOnlyList<StagedProduct>>(businessId,locationId,null,false,(db,tx,scope)=>
        {
            using var cmd=db.CreateCommand();cmd.Transaction=tx;
            cmd.CommandText="""
                SELECT bp.Id,bp.DisplayName,u.Code,bp.SellingPricePaise,bp.TrackStock,bp.SkuKey,bp.Revision,
                    (SELECT pc.CodeKey FROM ProductCodes pc WHERE pc.BusinessId=bp.BusinessId AND pc.BusinessProductId=bp.Id ORDER BY pc.Id LIMIT 1)
                FROM BusinessProducts bp JOIN Products p ON p.Id=bp.ProductId
                JOIN Units u ON u.Id=p.BaseUnitId
                WHERE bp.BusinessId=$b AND bp.Active=1 AND p.Active=1 AND u.Active=1
                    AND ($key='' OR bp.SkuKey=$key OR EXISTS(
                        SELECT 1 FROM ProductCodes pc WHERE pc.BusinessId=bp.BusinessId AND pc.BusinessProductId=bp.Id AND pc.CodeKey=$code)
                        OR bp.SearchKey LIKE $prefix ESCAPE '!')
                ORDER BY CASE WHEN bp.SkuKey=$key OR EXISTS(
                    SELECT 1 FROM ProductCodes pc WHERE pc.BusinessId=bp.BusinessId AND pc.BusinessProductId=bp.Id AND pc.CodeKey=$code)
                    THEN 0 ELSE 1 END,bp.SearchKey,bp.Id LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$b",scope.BusinessId);cmd.Parameters.AddWithValue("$key",key);
            cmd.Parameters.AddWithValue("$code",exactCode);cmd.Parameters.AddWithValue("$prefix",prefix);cmd.Parameters.AddWithValue("$limit",limit);
            var result=new List<StagedProduct>();
            using var row=cmd.ExecuteReader();
            while(row.Read()) result.Add(new StagedProduct(row.GetInt64(0),row.GetString(1),row.GetString(2),
                row.IsDBNull(3)?null:row.GetInt64(3),row.GetInt64(4)==1,row.IsDBNull(5)?null:row.GetString(5),row.GetInt64(6),row.IsDBNull(7)?null:row.GetString(7)));
            return result.AsReadOnly();
        });
    }

    public long UpdateStagedPrice(long businessId,long locationId,long expectedSettingsRevision,
        long listingId,long expectedProductRevision,long? sellingPricePaise)
    {
        ValidatePrice(sellingPricePaise);
        return Catalogue(businessId,locationId,expectedSettingsRevision,true,(db,tx,scope)=>
        {
            using var cmd=db.CreateCommand();cmd.Transaction=tx;
            cmd.CommandText="""
                UPDATE BusinessProducts SET SellingPricePaise=$price,Revision=Revision+1
                WHERE BusinessId=$business AND Id=$id AND Active=1 AND Revision=$revision
                RETURNING Revision;
                """;
            cmd.Parameters.AddWithValue("$price",(object?)sellingPricePaise??DBNull.Value);
            cmd.Parameters.AddWithValue("$business",scope.BusinessId);cmd.Parameters.AddWithValue("$id",listingId);
            cmd.Parameters.AddWithValue("$revision",expectedProductRevision);
            object? result=cmd.ExecuteScalar();
            if(result is null) throw new InvalidOperationException("Product unavailable or changed; reload.");
            WriteCatalogueAudit(db,tx,scope,"StageProductPrice",listingId);
            return Convert.ToInt64(result);
        });
    }

    private static void ValidatePrice(long? price)
    {
        if(price.HasValue && (price.Value<1 || price.Value>100000000000))
            throw new ArgumentOutOfRangeException(nameof(price),"Use a positive selling price in paise or leave it blank.");
    }

    private static void WriteCatalogueAudit(SqliteConnection db,SqliteTransaction tx,OwnerBusinessPreview scope,string action,long listingId)
    {
        using var cmd=db.CreateCommand();cmd.Transaction=tx;
        cmd.CommandText="""
            INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
            VALUES($b,$u,$action,'BusinessProduct',$now,$summary);
            """;
        cmd.Parameters.AddWithValue("$b",scope.BusinessId);cmd.Parameters.AddWithValue("$u",scope.OwnerId);
        cmd.Parameters.AddWithValue("$action",action);cmd.Parameters.AddWithValue("$now",DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$summary","Listing #"+listingId);cmd.ExecuteNonQuery();
    }
}
