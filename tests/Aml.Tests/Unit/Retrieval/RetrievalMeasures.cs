using Aml.Core.Retrieval;

namespace Aml.Tests.Unit.Retrieval;

/// <summary>Measures of the list index the tests state their expectations in; the product computes neither.</summary>
internal static class RetrievalMeasures
{
    /// <summary>
    /// Recall@K over labelled queries: the share whose expected Profile is among the first <paramref name="k"/> candidates
    /// <see cref="ProfileIndex.Search(string, int)"/> returns for the name. The tiers count toward K like any other candidate.
    /// </summary>
    public static double RecallAtK(this ProfileIndex index, IReadOnlyList<(string Name, string ExpectedProfileId)> queries, int k)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(k, 1);
        if (queries.Count == 0) return 0;
        return (double)queries.Count(q => index.Search(q.Name, k).Take(k).Any(c => c.ProfileId == q.ExpectedProfileId)) / queries.Count;
    }

    /// <summary>Character n-gram Dice coefficient between two names, the NGRAM route's score, counted directly (the index
    /// counts it from its term numbers).</summary>
    public static double NGramScore(string a, string b)
    {
        var x = NameTerms.Grams(NameTerms.Key(a));
        var y = NameTerms.Grams(NameTerms.Key(b));
        return TermOverlap.Dice(x.Count, y.Count, y.Count(x.Contains));
    }
}
