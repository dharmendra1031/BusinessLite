using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using BusinessLite.Core.Database;
using BusinessLite.Core.Security;
using BusinessLite.Core.Setup;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Products;

internal sealed record ReceiptInput(long ProductId, long ProductRevision, long UnitId, long QuantityTicks, long? UnitCostPaise);
internal sealed record IncomingReceipt(long Id, string Series, long Number, long TotalPaise);
internal sealed record IncomingLine(PosPreviewProduct Product, StagedProductUnit Unit, long Quantity, long BaseTicks, long? Cost, long Rate, bool Tracked);

// Internal testable transaction foundation; no preview or UI authorization bypass.
// The live operational entry point must separately enforce licence and session policy.
internal static class IncomingStockWriter
{
    internal static IncomingReceipt PostPurchase(string path, OwnerBusinessPreview identity, string key,
        IReadOnlyList<ReceiptInput> lines, long expectedTotal, long? supplierId, string? invoiceReference,
        long cash, long upi, bool upiConfirmed, bool credit = false) =>
        Post(path, identity, key, lines, false, expectedTotal, supplierId, invoiceReference, cash, upi, upiConfirmed, credit);

    internal static IncomingReceipt PostOpening(string path, OwnerBusinessPreview identity, string key,
        IReadOnlyList<ReceiptInput> lines) =>
        Post(path, identity, key, lines, true, 0, null, null, 0, 0, false, false);

    private static IncomingReceipt Post(string path, OwnerBusinessPreview identity, string key,
        IReadOnlyList<ReceiptInput> inputs, bool opening, long expectedTotal, long? supplierId,
        string? reference, long cash, long upi, bool upiConfirmed, bool credit)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (inputs.Count is < 1 or > 200 || !Guid.TryParseExact(key, "N", out _))
            throw new ArgumentException("A valid request key and 1–200 lines are required.");
        reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim().ToUpperInvariant();
        if (reference?.Length > 128 || supplierId is <= 0 || (reference is not null && supplierId is null))
            throw new ArgumentException("Enter a valid supplier invoice reference.");
        var snapshot = inputs.ToArray();
        string type = opening ? "StockOpening" : "PurchaseInvoice";
        string series = opening ? "O" : "P";
        string hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            identity.BusinessId,
            identity.LocationId,
            identity.OwnerId,
            identity.SettingsRevision,
            type,
            expectedTotal,
            supplierId,
            reference,
            cash,
            upi,
            upiConfirmed,
            Lines = snapshot
        })));
        if (credit)
            hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(hash + ":credit")));
        using var db = LocalDatabase.Open(path);
        using var tx = db.BeginTransaction(deferred: false);
        var scope = OwnerScopeRepository.ReadScopes(db, tx, identity.OwnerId, identity.BusinessId,
            identity.LocationId, identity.InstallationId, identity.SecurityRevision).SingleOrDefault()
            ?? throw new UnauthorizedAccessException("Business scope denied.");
        if (!scope.InstallationSetupComplete || !scope.BusinessSetupComplete)
            throw new InvalidOperationException("Complete installation and business setup first.");
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        void Set(string sql, params (string Name, object? Value)[] args)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = sql;
            foreach (var (name, value) in args)
                cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        Set("""
            SELECT Id,Series,Number,TotalPaise,RequestHash,LocationId,ActorUserId,Type,State
            FROM Documents WHERE BusinessId=$b AND RequestKey=$key;
            """, ("$b", scope.BusinessId), ("$key", key));
        IncomingReceipt? replay = null;
        using (var row = cmd.ExecuteReader())
        {
            if (row.Read())
            {
                if (row.GetString(4) != hash || row.GetInt64(5) != scope.LocationId ||
                    row.GetInt64(6) != scope.OwnerId || row.GetString(7) != type || row.GetString(8) != "Posted")
                    throw new InvalidOperationException("Request key belongs to a different transaction.");
                replay = new(row.GetInt64(0), row.GetString(1), row.GetInt64(2), row.GetInt64(3));
            }
        }
        if (replay is not null)
        {
            tx.Commit();
            return replay;
        }
        if (scope.SettingsRevision != identity.SettingsRevision ||
            !scope.Modules.HasFlag(opening ? ShopModules.Inventory : ShopModules.Purchase))
            throw new InvalidOperationException("Required module is disabled or settings changed.");
        if (!opening && scope.Modules.HasFlag(ShopModules.CashRegister) && cash > 0)
            throw new InvalidOperationException("Purchase drawer posting is not yet supported.");
        string? supplier = null;
        if (supplierId.HasValue)
        {
            if (!scope.Modules.HasFlag(ShopModules.Supplier))
                throw new InvalidOperationException("Supplier module is disabled.");
            Set("SELECT Name FROM Parties WHERE BusinessId=$b AND Id=$p AND Active=1 AND Role IN ('Supplier','Both');",
                ("$b", scope.BusinessId), ("$p", supplierId));
            supplier = cmd.ExecuteScalar() as string ?? throw new ArgumentException("Select an active supplier.");
            if (reference is not null)
            {
                Set("""
                    SELECT EXISTS(SELECT 1 FROM Documents WHERE BusinessId=$b AND Type='PurchaseInvoice'
                        AND State='Posted' AND PartyId=$p AND SupplierInvoiceReference=$ref COLLATE NOCASE);
                    """, ("$b", scope.BusinessId), ("$p", supplierId), ("$ref", reference));
                if (Convert.ToInt64(cmd.ExecuteScalar()) != 0)
                    throw new InvalidOperationException("Supplier invoice reference already posted.");
            }
        }
        var products = new Dictionary<long, PosPreviewProduct>();
        var tracked = new Dictionary<long, bool>();
        var seen = new HashSet<(long, long)>();
        var lines = new List<IncomingLine>();
        long total = 0;
        foreach (var input in snapshot)
        {
            if (!seen.Add((input.ProductId, input.UnitId)))
                throw new ArgumentException("Combine identical product and unit lines.");
            if (!products.TryGetValue(input.ProductId, out var product))
            {
                product = ProductRepository.ReadPosPreview(db, tx, scope, input.ProductId);
                products.Add(input.ProductId, product);
                Set("SELECT TrackStock FROM BusinessProducts WHERE BusinessId=$b AND Id=$p AND Active=1;",
                    ("$b", scope.BusinessId), ("$p", input.ProductId));
                tracked.Add(input.ProductId, Convert.ToInt64(cmd.ExecuteScalar()
                    ?? throw new InvalidOperationException("Product unavailable.")) == 1);
            }
            var unit = product.Units.SingleOrDefault(u => u.Id == input.UnitId);
            if (product.Revision != input.ProductRevision || unit is null)
                throw new ArgumentException("Product or unit changed; reload.");
            bool track = tracked[input.ProductId];
            if ((opening && !track) || (track && !scope.Modules.HasFlag(ShopModules.Inventory)))
                throw new InvalidOperationException("Tracked stock requires inventory ON.");
            long baseTicks = QuantityConversion.ToBaseTicks(input.QuantityTicks, unit.TicksPerUnit,
                product.Units.Single(u => u.IsBase).TicksPerUnit, unit.Numerator, unit.Denominator);
            if ((!opening && !input.UnitCostPaise.HasValue) || input.UnitCostPaise is < 0 or > 100_000_000_000)
                throw new ArgumentException("Enter a valid unit cost.");
            long? cost = input.UnitCostPaise is long rate
                ? rate == 0 ? 0L : QuantityConversion.CalculateGross(input.QuantityTicks, unit.TicksPerUnit, rate)
                : null;
            total = checked(total + (opening ? 0 : cost!.Value));
            if (total > QuantityConversion.MaximumLinePaise)
                throw new ArgumentException("Purchase exceeds supported total.");
            lines.Add(new(product, unit, input.QuantityTicks, baseTicks, cost, input.UnitCostPaise ?? 0, track));
        }
        if (total != expectedTotal)
            throw new ArgumentException("Invoice total changed; review purchase.");
        if (!opening)
        {
            if (credit && (!scope.Modules.HasFlag(ShopModules.SupplierPayables) || supplierId is null))
                throw new InvalidOperationException("Supplier credit requires an active named supplier and payables enabled.");
            var allocation = SaleSettlement.Calculate(total, cash, upi, cash, credit, upiConfirmed);
            if (credit && allocation.OutstandingPaise <= 0)
                throw new ArgumentException("Credit purchase requires a positive outstanding amount.");
        }

        Set("SELECT TimeZoneId FROM Businesses WHERE Id=$b;", ("$b", scope.BusinessId));
        string zone = (string)(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Business timezone unavailable."));
        var now = DateTime.UtcNow;
        string utc = now.ToString("O", CultureInfo.InvariantCulture);
        string date = BusinessDate.FromUtc(now, zone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Set("""
            INSERT INTO NumberSequences(BusinessId,Type,Series,NextNumber) VALUES($b,$type,$series,1)
            ON CONFLICT(BusinessId,Type,Series) DO NOTHING;
            """, ("$b", scope.BusinessId), ("$type", type), ("$series", series));
        cmd.ExecuteNonQuery();
        Set("""
            UPDATE NumberSequences SET NextNumber=NextNumber+1
            WHERE BusinessId=$b AND Type=$type AND Series=$series AND NextNumber<1000000000000 RETURNING NextNumber-1;
            """, ("$b", scope.BusinessId), ("$type", type), ("$series", series));
        long number = Convert.ToInt64(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Sequence unavailable."));
        Set("""
            INSERT INTO Documents(BusinessId,LocationId,Type,State,Series,PartyId,Currency,BusinessDate,CreatedUtc,
                ActorUserId,SubtotalPaise,DiscountPaise,TotalPaise,PartyNameSnapshot,InventoryTracked,SupplierInvoiceReference)
            VALUES($b,$l,$type,'Draft',$series,$party,$currency,$date,$utc,$actor,$total,0,$total,$name,$tracked,$ref)
            RETURNING Id;
            """, ("$b", scope.BusinessId), ("$l", scope.LocationId), ("$type", type), ("$series", series),
            ("$party", supplierId), ("$currency", scope.Currency), ("$date", date), ("$utc", utc),
            ("$actor", scope.OwnerId), ("$total", total), ("$name", supplier),
            ("$tracked", lines.Any(l => l.Tracked) ? 1 : 0), ("$ref", reference));
        long id = Convert.ToInt64(cmd.ExecuteScalar());
        int lineNo = 0;
        var balances = new Dictionary<long, SaleStockBalance>();
        foreach (var line in lines)
        {
            long gross = opening ? 0 : line.Cost!.Value;
            Set("""
                INSERT INTO DocumentLines(BusinessId,DocumentId,LineNo,BusinessProductId,ProductUnitId,
                    ProductNameSnapshot,UnitCodeSnapshot,QuantityTicks,BaseQuantityTicks,ConversionNumerator,
                    ConversionDenominator,RatePaise,GrossPaise,DiscountPaise,NetPaise,CostPaise,StockApplicable)
                VALUES($b,$doc,$no,$p,$unit,$name,$code,$qty,$base,$n,$d,$rate,$gross,0,$gross,$cost,$tracked)
                RETURNING Id;
                """, ("$b", scope.BusinessId), ("$doc", id), ("$no", ++lineNo), ("$p", line.Product.Id),
                ("$unit", line.Unit.Id), ("$name", line.Product.Name), ("$code", line.Unit.UnitCode),
                ("$qty", line.Quantity), ("$base", line.BaseTicks), ("$n", line.Unit.Numerator),
                ("$d", line.Unit.Denominator), ("$rate", line.Rate), ("$gross", gross),
                ("$cost", line.Cost), ("$tracked", line.Tracked ? 1 : 0));
            long sourceLine = Convert.ToInt64(cmd.ExecuteScalar());
            if (!line.Tracked) continue;
            if (!balances.TryGetValue(line.Product.Id, out var balance))
            {
                balance = IncomingStockPosting.Load(db, tx, scope, line.Product.Id, opening);
                balances.Add(line.Product.Id, balance);
            }
            IncomingStockPosting.Add(db, tx, scope, balance, sourceLine, line.BaseTicks, line.Cost,
                opening ? "Opening" : "Purchase", utc);
        }
        void Pay(string method, long amount)
        {
            if (amount == 0) return;
            Set("""
                INSERT INTO Payments(BusinessId,LocationId,PartyId,Direction,Method,Purpose,AmountPaise,
                    Currency,CreatedUtc,ActorUserId,RequestKey,RequestHash)
                VALUES($b,$l,$party,'OUT',$method,'Purchase',$amount,$currency,$utc,$actor,$key,$hash)
                RETURNING Id;
                """, ("$b", scope.BusinessId), ("$l", scope.LocationId), ("$party", supplierId),
                ("$method", method), ("$amount", amount), ("$currency", scope.Currency),
                ("$utc", utc), ("$actor", scope.OwnerId), ("$key", key + ":" + method), ("$hash", hash));
            long payment = Convert.ToInt64(cmd.ExecuteScalar());
            Set("""
                INSERT INTO PaymentAllocations(BusinessId,PaymentId,DocumentId,Currency,AppliedPaise)
                VALUES($b,$pay,$doc,$currency,$amount);
                """, ("$b", scope.BusinessId), ("$pay", payment), ("$doc", id),
                ("$currency", scope.Currency), ("$amount", amount));
            cmd.ExecuteNonQuery();
        }
        if (!opening)
        {
            Pay("Cash", cash);
            Pay("UPI", upi);
        }
        Set("""
            UPDATE Documents SET State='Posted',Number=$number,PostedUtc=$utc,RequestKey=$key,RequestHash=$hash
            WHERE BusinessId=$b AND Id=$doc AND State='Draft';
            """, ("$number", number), ("$utc", utc), ("$key", key), ("$hash", hash),
            ("$b", scope.BusinessId), ("$doc", id));
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Posting failed.");
        Set("""
            INSERT INTO AuditEvents(BusinessId,ActorUserId,Action,Target,CreatedUtc,Summary)
            VALUES($b,$actor,$action,'Document',$utc,$summary);
            """, ("$b", scope.BusinessId), ("$actor", scope.OwnerId),
            ("$action", opening ? "PostOpening" : "PostPurchase"), ("$utc", utc), ("$summary", type + " #" + id));
        cmd.ExecuteNonQuery();
        tx.Commit();
        return new(id, series, number, total);
    }
}
