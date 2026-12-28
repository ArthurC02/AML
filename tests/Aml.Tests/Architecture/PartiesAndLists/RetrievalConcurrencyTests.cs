using Aml.Core.PartiesAndLists.Retrieval;

namespace Aml.Tests.Architecture.PartiesAndLists;

[Architecture(typeof(ProfileIndex))]
public class RetrievalConcurrencyTests
{
    [Fact]
    public void A_search_scored_in_parallel_ranks_by_score_then_name_the_same_every_time()
    {
        var index = new ProfileIndex(Enumerable.Range(0, 6000)
            .Select(i => PairInputs.Listed($"陳{(char)('一' + i % 50)}{(char)('一' + i / 50 % 50)}") with { ProfileKey = ProfileKey.Of($"DJ:{i}") }).ToList());
        var first = index.Search("陳一明", 25);
        Assert.Equal(25, first.Count);
        Assert.Equal(first.OrderByDescending(c => c.Score).ThenBy(c => c.MatchedName, StringComparer.Ordinal).ThenBy(c => c.ProfileKey.ToString(), StringComparer.Ordinal), first);
        for (var run = 0; run < 5; run++) Assert.Equal(first, index.Search("陳一明", 25));
    }
}
