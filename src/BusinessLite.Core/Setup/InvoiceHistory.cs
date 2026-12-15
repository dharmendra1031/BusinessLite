using System.Globalization;
using BusinessLite.Core.Database;
using BusinessLite.Core.Products;
using BusinessLite.Core.Security;
using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

internal sealed record InvoiceListRow(long Id, string Number, string Date, string Customer, long TotalPaise);
internal sealed record OrderRegisterRow(long Id, string Number, string Date, string Customer, long Total, long Received, bool Returned = false)
{
    public long Balance => Total - Received;
    public string PaymentStatus => Returned ? "Returned" : Balance == 0 ? "Paid" : Received == 0 ? "Unpaid" : "Partial";
}
internal sealed record OrderRegisterPage(IReadOnlyList<OrderRegisterRow> Rows, long Count, long Total, long Received)
{
    public long Balance => Total - Received;
}
internal sealed record InvoiceLine(int Number, string Name, decimal Quantity, string Unit, long RatePaise, long TotalPaise,
    string? PackingLabel = null)
{
    public string DisplayUnit => PackingLabel ?? Unit;
}
internal sealed record InvoiceSnapshot(string Merchant, string Address, string Phone, string Number, string Date,
    string Currency, string Customer, string Layout, long Subtotal, long Discount, long Total,
    long Cash, long Upi, long Tender, long Change, long Outstanding, string DueDate,
    IReadOnlyList<InvoiceLine> Lines, long ExchangeCreditPaise = 0, long RoundOffPaise = 0);

public sealed partial class OwnerPreviewSession
{
    internal string? ReadPrinter(OwnerBusinessPreview expected)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected);
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: true);
            RequireInvoiceScope(db, tx, scope);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT PrinterName FROM Locations WHERE BusinessId=$b AND Id=$l;";
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$l", scope.LocationId);
            return cmd.ExecuteScalar() as string;
        }
    }

    internal bool SavePrinter(OwnerBusinessPreview expected, string printer)
    {
        if (string.IsNullOrWhiteSpace(printer) || printer.Length > 256)
            throw new ArgumentException("Select a valid printer.");
        lock (gate)
        {
            var scope = OperationalScope(expected);
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: false);
            RequireInvoiceScope(db, tx, scope);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE Locations SET PrinterName=$printer WHERE BusinessId=$b AND Id=$l AND Active=1;";
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$l", scope.LocationId);
            cmd.Parameters.AddWithValue("$printer", printer);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Location unavailable.");
            tx.Commit();
            return true;
        }
    }

    internal IReadOnlyList<InvoiceListRow> ReadInvoiceHistory(OwnerBusinessPreview expected, long beforeId = long.MaxValue)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected);
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: true);
            RequireInvoiceScope(db, tx, scope);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            bool v10 = DocumentPayable.HasRoundOff(db, tx);
            cmd.CommandText = $"""
                SELECT Id,Series,Number,BusinessDate,COALESCE(PartyNameSnapshot,''),{DocumentPayable.Sql("d", v10)}
                FROM Documents d WHERE BusinessId=$b AND LocationId=$l AND Type='Sale' AND State='Posted'
                    AND Id<$before ORDER BY Id DESC LIMIT 51;
                """;
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$l", scope.LocationId);
            cmd.Parameters.AddWithValue("$before", beforeId);
            using var row = cmd.ExecuteReader();
            var list = new List<InvoiceListRow>();
            while (row.Read())
                list.Add(new(row.GetInt64(0), row.GetString(1) + "-" + row.GetInt64(2), row.GetString(3),
                    row.GetString(4), row.GetInt64(5)));
            return list.AsReadOnly();
        }
    }

    // Live receipt allocations; returns and reversals remain fail-closed until supported.
    internal OrderRegisterPage ReadOrderRegister(OwnerBusinessPreview expected, long before, string search, string payment, DateOnly? from = null, DateOnly? to = null)
    {
        search = search.Trim();
        if (search.Length > 200 || before <= 0 || (from.HasValue && to.HasValue && from.Value > to.Value) ||
            payment is not ("All" or "Paid" or "Partial" or "Unpaid" or "Returned"))
            throw new ArgumentException("Invalid order filter.");
        lock (gate)
        {
            var scope = OperationalScope(expected);
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: true);
            RequireInvoiceScope(db, tx, scope);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$l", scope.LocationId);
            cmd.Parameters.AddWithValue("$search", search);
            cmd.Parameters.AddWithValue("$payment", payment);
            cmd.Parameters.AddWithValue("$currency", scope.Currency);
            cmd.Parameters.AddWithValue("$from", (object?)from?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$to", (object?)to?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? DBNull.Value);
            bool v10 = DocumentPayable.HasRoundOff(db, tx);
            string query = $"""
                WITH orders AS MATERIALIZED (
                    SELECT d.Id,d.Series||'-'||d.Number AS InvoiceNo,d.BusinessDate,
                        COALESCE(d.PartyNameSnapshot,'') AS Customer,{FullSaleReturn.NetTotalFor(v10)} AS TotalPaise,
                        {FullSaleReturn.Returned} AS Returned,
                        COALESCE((SELECT SUM(CASE WHEN p.Direction='OUT' THEN -a.AppliedPaise ELSE a.AppliedPaise END)
                            FROM PaymentAllocations a JOIN Payments p ON p.BusinessId=a.BusinessId AND p.Id=a.PaymentId
                            WHERE a.BusinessId=d.BusinessId AND a.DocumentId=d.Id
                                ),0)+{ExchangeCredit.NetFor(v10)} AS Received,
                        CASE WHEN {FullSaleReturn.InvalidLinksFor(v10)}
                        OR EXISTS(SELECT 1 FROM PaymentAllocations a LEFT JOIN Payments p
                            ON p.BusinessId=a.BusinessId AND p.Id=a.PaymentId
                            WHERE a.BusinessId=d.BusinessId AND a.DocumentId=d.Id AND
                            (p.Id IS NULL OR p.PartyId IS NOT d.PartyId OR p.LocationId<>d.LocationId
                            OR p.Currency<>d.Currency OR a.AppliedPaise<>p.AmountPaise
                            OR NOT ({CollectionReversal.ValidSalePayment} OR {FullSaleReturn.ValidRefundFor(v10)})
                            OR (SELECT COUNT(*) FROM PaymentAllocations ax WHERE ax.BusinessId=p.BusinessId AND ax.PaymentId=p.Id)<>1))
                        OR d.Currency<>$currency THEN 1 ELSE 0 END AS Invalid
                    FROM Documents d LEFT JOIN Parties party ON party.BusinessId=d.BusinessId AND party.Id=d.PartyId
                    WHERE d.BusinessId=$b AND d.LocationId=$l AND d.Type='Sale' AND d.State='Posted'
                        AND ($from IS NULL OR d.BusinessDate >= $from) AND ($to IS NULL OR d.BusinessDate <= $to)
                        AND ($search='' OR instr(lower(d.Series||'-'||d.Number),lower($search))>0
                            OR instr(lower(COALESCE(d.PartyNameSnapshot,'')),lower($search))>0
                            OR instr(COALESCE(party.Phone,''),$search)>0)
                ), filtered AS (
                    SELECT * FROM orders WHERE $payment='All'
                        OR ($payment='Returned' AND Returned=1)
                        OR ($payment='Paid' AND Returned=0 AND Received=TotalPaise)
                        OR ($payment='Partial' AND Received>0 AND Received<TotalPaise)
                        OR ($payment='Unpaid' AND Received=0 AND TotalPaise>0)
                )
                """;
            // Materialize validated balances once for both totals and the page.
            // LEFT JOIN preserves the totals row even when the cursor has no more rows.
            cmd.Parameters.AddWithValue("$before", before);
            cmd.CommandText = query + """
                , totals AS (
                    SELECT COUNT(*) AS RowCount,COALESCE(SUM(TotalPaise),0) AS Total,
                        COALESCE(SUM(Received),0) AS Received,
                        (SELECT COUNT(*) FROM orders WHERE Invalid<>0 OR TotalPaise<0 OR Received>TotalPaise OR Received<0) AS Invalid
                    FROM filtered
                ), page AS (
                    SELECT Id,InvoiceNo,BusinessDate,Customer,TotalPaise,Received,Returned
                    FROM filtered WHERE Id<$before ORDER BY Id DESC LIMIT 51
                )
                SELECT t.RowCount,t.Total,t.Received,t.Invalid,
                    p.Id,p.InvoiceNo,p.BusinessDate,p.Customer,p.TotalPaise,p.Received,p.Returned
                FROM totals t LEFT JOIN page p ON 1=1 ORDER BY p.Id DESC;
                """;
            long count, total, received;
            var rows = new List<OrderRegisterRow>();
            using (var reader = cmd.ExecuteReader())
            {
                if (!reader.Read() || reader.GetInt64(3) != 0)
                    throw new InvalidOperationException("Order totals require reconciliation.");
                count = reader.GetInt64(0);
                total = reader.GetInt64(1);
                received = reader.GetInt64(2);
                do
                {
                    if (!reader.IsDBNull(4))
                        rows.Add(new(reader.GetInt64(4), reader.GetString(5), reader.GetString(6),
                            reader.GetString(7), reader.GetInt64(8), reader.GetInt64(9), reader.GetInt64(10) != 0));
                } while (reader.Read());
            }
            tx.Commit();
            return new(rows.AsReadOnly(), count, total, received);
        }
    }

    private void RequireInvoiceScope(SqliteConnection db, SqliteTransaction tx, OwnerBusinessPreview scope)
    {
        if (OwnerScopeRepository.ReadScopes(db, tx, ownerId, scope.BusinessId, scope.LocationId,
            installationId, securityRevision).Count != 1)
            throw new UnauthorizedAccessException("Invoice access denied.");
    }

    internal InvoiceSnapshot ReadPostedInvoice(OwnerBusinessPreview expected, long id)
    {
        lock (gate)
        {
            var scope = OperationalScope(expected);
            using var db = LocalDatabase.Open(path);
            using var tx = db.BeginTransaction(deferred: true);
            RequireInvoiceScope(db, tx, scope);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$b", scope.BusinessId);
            cmd.Parameters.AddWithValue("$l", scope.LocationId);
            cmd.Parameters.AddWithValue("$id", id);
            bool v10 = DocumentPayable.HasRoundOff(db, tx);
            string roundOffSql = v10 ? "COALESCE(d.RoundOffPaise,0)" : "0";
            cmd.CommandText = $"""
                SELECT r.MerchantName,COALESCE(r.Address,''),COALESCE(r.Phone,''),d.Series,d.Number,d.BusinessDate,
                    d.Currency,COALESCE(d.PartyNameSnapshot,''),r.Layout,d.SubtotalPaise,d.DiscountPaise,d.TotalPaise,
                    COALESCE(d.CreditDueDate,''),d.RequestKey,d.RequestHash,d.PartyId,{ExchangeCredit.IncomingFor(v10)},{FullSaleReturn.InvalidLinksFor(v10)},{roundOffSql}
                FROM Documents d JOIN ReceiptProfiles r ON r.BusinessId=d.BusinessId AND r.Id=d.ReceiptProfileId
                WHERE d.BusinessId=$b AND d.LocationId=$l AND d.Id=$id AND d.Type='Sale' AND d.State='Posted';
                """;
            string merchant, address, phone, number, date, currency, customer, layout, due, key, hash;
            long subtotal, discount, total, exchangeCredit, roundOff;
            long? party;
            using (var row = cmd.ExecuteReader())
            {
                if (!row.Read()) throw new InvalidOperationException("Posted invoice unavailable in this business and location.");
                merchant = row.GetString(0);
                address = row.GetString(1);
                phone = row.GetString(2);
                number = row.GetString(3) + "-" + row.GetInt64(4);
                date = row.GetString(5);
                currency = row.GetString(6);
                customer = row.GetString(7);
                layout = row.GetString(8);
                subtotal = row.GetInt64(9);
                discount = row.GetInt64(10);
                total = row.GetInt64(11);
                due = row.GetString(12);
                key = row.GetString(13);
                hash = row.GetString(14);
                party = row.IsDBNull(15) ? null : row.GetInt64(15);
                exchangeCredit = row.GetInt64(16);
                roundOff = row.GetInt64(18);
                if (row.GetInt64(17) != 0 || exchangeCredit < 0 || exchangeCredit > total + roundOff)
                    throw new InvalidOperationException("Invoice links require reconciliation.");
            }
            cmd.Parameters.RemoveAt("$l");
            cmd.CommandText = """
                SELECT dl.LineNo,dl.ProductNameSnapshot,dl.QuantityTicks,u.TicksPerUnit,dl.UnitCodeSnapshot,
                    dl.RatePaise,dl.NetPaise,dl.GrossPaise,dl.ConversionNumerator,dl.ConversionDenominator,pu.IsBase,bu.Code
                FROM DocumentLines dl JOIN ProductUnits pu ON pu.BusinessId=dl.BusinessId
                    AND pu.BusinessProductId=dl.BusinessProductId AND pu.Id=dl.ProductUnitId
                JOIN Units u ON u.Id=pu.UnitId
                JOIN BusinessProducts bp ON bp.BusinessId=dl.BusinessId AND bp.Id=dl.BusinessProductId
                JOIN Products p ON p.Id=bp.ProductId
                JOIN Units bu ON bu.Id=p.BaseUnitId
                WHERE dl.BusinessId=$b AND dl.DocumentId=$id ORDER BY dl.LineNo;
                """;
            var lines = new List<InvoiceLine>();
            long gross = 0;
            using (var row = cmd.ExecuteReader())
            {
                while (row.Read())
                {
                    var historicalUnit = new StagedProductUnit(row.GetString(4), row.GetInt64(8), row.GetInt64(9),
                        row.GetInt64(10) == 1, row.GetInt32(3));
                    lines.Add(new(row.GetInt32(0), row.GetString(1), (decimal)row.GetInt64(2) / row.GetInt64(3),
                        row.GetString(4), row.GetInt64(5), row.GetInt64(6), historicalUnit.IsBase ? null : historicalUnit.Label(row.GetString(11))));
                    gross = checked(gross + row.GetInt64(7));
                }
            }
            if (lines.Count == 0 || lines.Count > 200 || lines.Sum(l => l.TotalPaise) != total || gross != subtotal)
                throw new InvalidOperationException("Invoice totals require reconciliation.");
            cmd.CommandText = """
                SELECT p.Method,p.AmountPaise,p.TenderPaise,p.ChangePaise,p.RequestKey,p.RequestHash,
                    p.Direction,p.Currency,p.PartyId,p.LocationId,a.AppliedPaise
                FROM PaymentAllocations a JOIN Payments p ON p.BusinessId=a.BusinessId AND p.Id=a.PaymentId
                WHERE a.BusinessId=$b AND a.DocumentId=$id AND p.Purpose='Sale';
                """;
            long cash = 0, upi = 0, tender = 0, change = 0;
            using (var row = cmd.ExecuteReader())
            {
                while (row.Read())
                {
                    string method = row.GetString(0);
                    long amount = row.GetInt64(1);
                    if (row.GetString(4) != key + ":" + method || row.GetString(5) != hash ||
                        row.GetString(6) != "IN" || row.GetString(7) != currency ||
                        (row.IsDBNull(8) ? (long?)null : row.GetInt64(8)) != party ||
                        row.GetInt64(9) != scope.LocationId || row.GetInt64(10) != amount)
                        throw new InvalidOperationException("Original payment requires reconciliation.");
                    if (method == "Cash" && cash == 0)
                    {
                        cash = amount;
                        tender = row.GetInt64(2);
                        change = row.GetInt64(3);
                    }
                    else if (method == "UPI" && upi == 0) upi = amount;
                    else throw new InvalidOperationException("Duplicate or unsupported original payment.");
                }
            }
            long payable = checked(total + roundOff);
            var allocation = SaleSettlement.Calculate(payable - exchangeCredit, cash, upi, tender, due.Length > 0, upi > 0);
            if (allocation.ChangePaise != change || (allocation.OutstandingPaise > 0 && customer.Length == 0))
                throw new InvalidOperationException("Original settlement requires reconciliation.");
            return new(merchant, address, phone, number, date, currency, customer, layout, subtotal, discount,
                payable, cash, upi, tender, change, allocation.OutstandingPaise, due, lines.AsReadOnly(), exchangeCredit, roundOff);
        }
    }
}
