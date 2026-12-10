using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.MatchEval;

internal enum StrictGrade { None, OneError, SameReading, SameName }

internal static partial class LayerScreen
{
    private static StrictGrade StrictName(Form[] own, Form[] other, Parameters config)
    {
        var best = StrictGrade.None;
        foreach (var a in own)
            foreach (var b in other)
            {
                if (a.Exact.Count == 0 || b.Exact.Count == 0) continue;
                if (a.Exact.Overlaps(b.Exact)) return StrictGrade.SameName;
                bool hanA = NameTerms.IsCjk(a.Key), hanB = NameTerms.IsCjk(b.Key);
                if (a.Readings.Overlaps(b.Readings))
                {
                    if (hanA != hanB) return StrictGrade.SameName;
                    best = StrictGrade.SameReading;
                    continue;
                }
                if (hanA != hanB || best >= StrictGrade.OneError) continue;
                if ((!hanA && OnePart(a.Tokens, b.Tokens)) ||
                    (hanA && config.Compounds.Any(s => s + a.Key == b.Key || s + b.Key == a.Key)))
                {
                    best = StrictGrade.OneError;
                    continue;
                }
                if (a.Key != b.Key && OneEdit(a.Key, b.Key, allowSwap: true)) best = StrictGrade.OneError;
            }
        return best;
    }

    private static bool OnePart(string[] a, string[] b)
    {
        if (a.Length > b.Length) (a, b) = (b, a);
        if (a.Length == 0 || b.Length != a.Length + 1) return false;
        int i = 0;
        while (i < a.Length && a[i] == b[i]) i++;
        return a.AsSpan(i).SequenceEqual(b.AsSpan(i + 1));
    }

    internal static void CheckStrictNames(System.Text.Json.JsonElement cfg)
    {
        var settings = Parameters.Read(cfg);
        StrictGrade GradeOf(string a, params string[] aliases) => StrictName(Forms([a], settings), Forms(aliases, settings), settings);
        if (GradeOf("甲乙丙丁", "甲乙丙�") != StrictGrade.None || GradeOf("Mark Vale", "Unrelated", "Vale Mark") != StrictGrade.SameName ||
            GradeOf("Mark Lee Vale", "Mark Vale") != StrictGrade.OneError || GradeOf("ABCD", "ACBD") != StrictGrade.OneError ||
            GradeOf("ABCD", "AXCY") != StrictGrade.None)
            throw new InvalidDataException("Strict aliases, name order, part or error count failed.");
        if (!OneEdit("𠀀甲乙", "𠀀乙甲", allowSwap: true) || OneEdit("CA", "ABC", allowSwap: true) ||
            !OnePart(["A", "C"], ["A", "B", "C"]) || OnePart(["A", "C"], ["B", "C", "D"]))
            throw new InvalidDataException("Strict name comparison failed.");
    }
}
