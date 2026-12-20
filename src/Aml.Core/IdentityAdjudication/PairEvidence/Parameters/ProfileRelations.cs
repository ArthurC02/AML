namespace Aml.Core.IdentityAdjudication.PairEvidence.Parameters;

internal static class ProfileRelations
{
    // ponytail: relation names seen in DJ exports and bank data; extend as new labels appear.
    private static readonly (string Relation, string[] Words)[] Written =
    [
        ("SPOUSE", ["WIFE", "HUSBAND", "配偶", "妻", "夫"]),
        ("PARENT", ["FATHER", "MOTHER", "父", "母", "父親", "母親"]),
        ("CHILD", ["SON", "DAUGHTER", "子", "女", "兒子", "女兒"]),
        ("SIBLING", ["BROTHER", "SISTER", "兄弟", "姊妹"]),
    ];

    private static readonly Dictionary<string, string> Canonical =
        Written.SelectMany(r => r.Words.Select(w => (Word: w, r.Relation))).ToDictionary(x => x.Word, x => x.Relation, StringComparer.Ordinal);

    public static string Of(string raw)
    {
        var key = raw.Trim().ToUpperInvariant();
        return Canonical.GetValueOrDefault(key, key);
    }
}
