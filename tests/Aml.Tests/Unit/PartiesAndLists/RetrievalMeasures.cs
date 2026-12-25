using Aml.Core.PartiesAndLists.Retrieval.Terms;

namespace Aml.Tests.Unit.PartiesAndLists;

internal static class RetrievalMeasures
{
    public static double NGramScore(string a, string b)
    {
        var x = NameTerms.Grams(NameTerms.Key(a));
        var y = NameTerms.Grams(NameTerms.Key(b));
        return TermOverlap.Dice(x.Count, y.Count, y.Count(x.Contains));
    }
}
