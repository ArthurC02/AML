using Aml.Core.PartiesAndLists.Retrieval.Terms;

namespace Aml.Tests.Unit.PartiesAndLists;

/// <summary>Measures of the list index the tests state their expectations in; the product computes neither.</summary>
internal static class RetrievalMeasures
{
    /// <summary>Character n-gram Dice coefficient between two names, the NGRAM route's score, counted directly (the index
    /// counts it from its term numbers).</summary>
    public static double NGramScore(string a, string b)
    {
        var x = NameTerms.Grams(NameTerms.Key(a));
        var y = NameTerms.Grams(NameTerms.Key(b));
        return TermOverlap.Dice(x.Count, y.Count, y.Count(x.Contains));
    }
}
