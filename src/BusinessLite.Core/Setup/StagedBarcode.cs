using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Setup;

public sealed partial class OwnerPreviewSession
{
    // Numeric 8/12/13/14-digit codes are treated as GTIN candidates. A
    // checksum-valid number is not evidence of verified manufacturer identity.
    public static string? NormalizeBarcode(string? input)
    {
        string code=(input??"").Trim().ToUpperInvariant();
        if(code.Length==0) return null;
        if(code.Length>128 || code.Any(char.IsControl) || code.Any(char.IsWhiteSpace))
            throw new ArgumentException("Barcode must be 1–128 characters without embedded spaces or control characters.");
        if(IsGtinCandidate(code))
            return TryCanonicalGtin(code)??throw new ArgumentException("Barcode check digit is invalid.");
        return code;
    }

    private static bool IsGtinCandidate(string code)=>
        (code.Length is 8 or 12 or 13 or 14) && code.All(c=>c is >= '0' and <= '9');

    internal static string? TryCanonicalGtin(string code)
    {
        if(!IsGtinCandidate(code)) return null;
        int sum=0,weight=3;
        for(int i=code.Length-2;i>=0;i--)
        {
            sum+=(code[i]-'0')*weight;weight=4-weight;
        }
        if((10-sum%10)%10!=code[^1]-'0') return null;
        return code.PadLeft(14,'0');
    }

    private static void CheckCodeAvailability(SqliteConnection db,SqliteTransaction tx,long businessId,string? sku,string? barcode)
    {
        using var cmd=db.CreateCommand();cmd.Transaction=tx;
        cmd.Parameters.AddWithValue("$b",businessId);
        if(sku is not null)
        {
            cmd.CommandText="SELECT EXISTS(SELECT 1 FROM ProductCodes WHERE BusinessId=$b AND CodeKey IN ($raw,$canonical));";
            cmd.Parameters.AddWithValue("$raw",sku);
            cmd.Parameters.AddWithValue("$canonical",TryCanonicalGtin(sku)??sku);
            if(Convert.ToInt64(cmd.ExecuteScalar())!=0)
                throw new ArgumentException("SKU conflicts with an existing barcode.");
        }
        if(barcode is null) return;
        cmd.Parameters.Clear();cmd.Parameters.AddWithValue("$b",businessId);
        // Check equivalent SKU spellings without scanning the catalogue.
        var candidates=new HashSet<string>(StringComparer.Ordinal){barcode};
        if(TryCanonicalGtin(barcode)==barcode)
            foreach(int length in new[]{8,12,13})
                if(barcode[..(14-length)].All(c=>c=='0')) candidates.Add(barcode[^length..]);
        var names=new List<string>();int index=0;
        foreach(string candidate in candidates)
        {
            string param="$c"+index++;names.Add(param);cmd.Parameters.AddWithValue(param,candidate);
        }
        cmd.CommandText="SELECT EXISTS(SELECT 1 FROM BusinessProducts WHERE BusinessId=$b AND SkuKey IN ("+
            string.Join(",",names)+"));";
        if(Convert.ToInt64(cmd.ExecuteScalar())!=0)
            throw new ArgumentException("Barcode conflicts with an existing SKU.");
        // Same-business barcode uniqueness is enforced by ProductCodes UNIQUE
        // within the caller's immediate transaction, including inactive listings.
    }
}
