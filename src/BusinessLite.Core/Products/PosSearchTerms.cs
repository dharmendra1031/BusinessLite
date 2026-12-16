using Microsoft.Data.Sqlite;

namespace BusinessLite.Core.Products;

// Small offline vocabulary. Matches complete query tokens in any order;
// never substitutes an item or automatically bills a fuzzy match.
internal static class PosSearchTerms
{
    private static readonly string[][] Synonyms =
    [
        ["ARHAR", "TOOR", "TUR", "अरहर", "तूर"],
        ["DAL", "DAAL", "दाल", "दालें", "LENTIL", "LENTILS"],
        ["CHINI", "CHEENI", "SUGAR", "चीनी", "शक्कर", "SHAKKAR"],
        ["ATTA", "AATA", "आटा", "FLOUR"],
        ["CHAWAL", "RICE", "चावल"],
        ["NAMAK", "SALT", "नमक"],
        ["TEL", "OIL", "तेल"],
        ["SARSO", "SARSON", "MUSTARD", "सरसों", "सरसो"],
        ["MOONG", "MUNG", "मूंग", "मूँग"],
        ["CHANA", "चना"],
        ["MASOOR", "मसूर"],
        ["URAD", "UDAD", "उड़द", "उरद"],
        ["HALDI", "TURMERIC", "हल्दी"],
        ["JEERA", "CUMIN", "जीरा"],
        ["DHANIYA", "CORIANDER", "धनिया"],
        ["CHAI", "TEA", "चाय", "चायपत्ती"],
        ["BISCUIT", "BISCUITS", "बिस्कुट"],
        ["SABUN", "SOAP", "साबुन"],
        ["KG", "किलो", "किलोग्राम"],
        ["GM", "GRAM", "ग्राम"],
        ["LTR", "LITRE", "LITER", "लीटर"]
    ];

    internal static void Apply(SqliteCommand cmd, string key)
    {
        var tokens = key.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length is < 1 or > 12) return;
        var conditions = new List<string>();
        int index = 0;
        foreach (string token in tokens)
        {
            var alternatives = Synonyms.FirstOrDefault(group => group.Contains(token, StringComparer.Ordinal)) ?? [token];
            var choices = new List<string>();
            foreach (string term in alternatives)
            {
                string parameter = "$term" + index++;
                cmd.Parameters.AddWithValue(parameter, "%" + term.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%");
                choices.Add("(bp.SearchKey LIKE " + parameter + " ESCAPE '!' OR COALESCE(p.Brand,'') LIKE " + parameter + " ESCAPE '!')");
            }
            conditions.Add("(" + string.Join(" OR ", choices) + ")");
        }
        cmd.CommandText = cmd.CommandText.Replace("/*smart*/ 0", string.Join(" AND ", conditions), StringComparison.Ordinal);
    }
}
