namespace BusinessLite.Core.Setup;

// A posted return funds its linked replacement sale without a cash/UPI entry.
// Exchange is the identity link; CreditOffset carries only the non-cash amount.
internal static class ExchangeCredit
{
    private const string Pair = """
        FROM DocumentLinks e
        JOIN Documents r ON r.BusinessId=e.BusinessId AND r.Id=e.FromDocumentId
        JOIN Documents n ON n.BusinessId=e.BusinessId AND n.Id=e.ToDocumentId
        JOIN DocumentLinks back ON back.BusinessId=r.BusinessId AND back.FromDocumentId=r.Id AND back.Kind='ReturnAgainstInvoice'
        JOIN Documents o ON o.BusinessId=back.BusinessId AND o.Id=back.ToDocumentId
        LEFT JOIN DocumentLinks c ON c.BusinessId=e.BusinessId AND c.FromDocumentId=r.Id AND c.ToDocumentId=n.Id AND c.Kind='CreditOffset'
        WHERE e.BusinessId=d.BusinessId AND e.Kind='Exchange'
            AND r.Type='SaleReturn' AND n.Type='Sale' AND o.Type='Sale'
            AND r.State='Posted' AND n.State='Posted' AND o.State='Posted' AND o.Id<>n.Id
            AND r.LocationId=o.LocationId AND n.LocationId=o.LocationId
            AND r.Currency=o.Currency AND n.Currency=o.Currency
            AND r.PartyId IS o.PartyId AND n.PartyId IS o.PartyId
            AND COALESCE(c.AppliedPaise,0)<=r.TotalPaise AND COALESCE(c.AppliedPaise,0)<=n.TotalPaise
            AND (SELECT COUNT(*) FROM DocumentLinks x WHERE x.BusinessId=r.BusinessId AND x.FromDocumentId=r.Id AND x.Kind='Exchange')=1
            AND (SELECT COUNT(*) FROM DocumentLinks x WHERE x.BusinessId=n.BusinessId AND x.ToDocumentId=n.Id AND x.Kind='Exchange')=1
            AND (SELECT COUNT(*) FROM DocumentLinks x WHERE x.BusinessId=r.BusinessId AND x.FromDocumentId=r.Id AND x.Kind='CreditOffset')=
                CASE WHEN c.Id IS NULL THEN 0 ELSE 1 END
        """;
    internal const string Incoming = "COALESCE((SELECT SUM(c.AppliedPaise) " + Pair + " AND n.Id=d.Id),0)";
    internal const string Outgoing = "COALESCE((SELECT SUM(c.AppliedPaise) " + Pair + " AND o.Id=d.Id),0)";
    internal const string Net = "(" + Incoming + "-" + Outgoing + ")";
    internal const string IncomingLinkCount = "COALESCE((SELECT SUM(CASE WHEN c.Id IS NULL THEN 1 ELSE 2 END) " + Pair + " AND n.Id=d.Id),0)";
    internal const string HasExchange = "EXISTS(SELECT 1 " + Pair + " AND (n.Id=d.Id OR o.Id=d.Id))";

    private static readonly string RoundedPair = Pair
        .Replace("r.TotalPaise", BusinessLite.Core.Database.DocumentPayable.Sql("r", true), StringComparison.Ordinal)
        .Replace("n.TotalPaise", BusinessLite.Core.Database.DocumentPayable.Sql("n", true), StringComparison.Ordinal);

    private static string For(string expression, bool v10) => v10
        ? expression.Replace(Pair, RoundedPair, StringComparison.Ordinal) : expression;
    internal static string IncomingFor(bool v10) => For(Incoming, v10);
    internal static string OutgoingFor(bool v10) => For(Outgoing, v10);
    internal static string NetFor(bool v10) => For(Net, v10);
    internal static string IncomingLinkCountFor(bool v10) => For(IncomingLinkCount, v10);
    internal static string HasExchangeFor(bool v10) => For(HasExchange, v10);
}
