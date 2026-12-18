using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Architecture.PartiesAndLists;

/// <summary>A list search scored in parallel ranks by score, then name, the same every time.</summary>
[Architecture(typeof(ProfileIndex))]
public class RetrievalConcurrencyTests
{
    private static SourceProfile Profile(string key, string[] names, IReadOnlyList<Document>? docs = null,
        IReadOnlyList<ProfileRelationship>? links = null, string recordType = "Person") =>
        new(ProfileKey.Of("DJ:" + key), Gender.Male, names, [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], links ?? [], null, [], [], docs, RecordType: recordType);

    [Fact]
    public void A_search_scored_in_parallel_ranks_by_score_then_name_the_same_every_time()
    {
        // Every alias shares the surname 陳, so the query reaches all 6000 and takes the parallel path.
        var index = new ProfileIndex(Enumerable.Range(0, 6000)
            .Select(i => Profile($"{i}", [$"陳{(char)('一' + i % 50)}{(char)('一' + i / 50 % 50)}"])).ToList());
        var first = index.Search("陳一明", 25);
        Assert.Equal(25, first.Count);
        Assert.Equal(first.OrderByDescending(c => c.Score).ThenBy(c => c.MatchedName, StringComparer.Ordinal).ThenBy(c => c.ProfileKey.ToString(), StringComparer.Ordinal), first);
        for (var run = 0; run < 5; run++) Assert.Equal(first, index.Search("陳一明", 25));
    }
}
