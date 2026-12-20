using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.PartiesAndLists;

/// <summary>List index and Profile merging.</summary>
[Unit(typeof(ProfileIndex), typeof(ProfileMerge))]
public class RetrievalAndScoringTests
{
    private static SourceProfile Profile(string key, string[] names, IReadOnlyList<Document>? docs = null,
        IReadOnlyList<ProfileRelationship>? links = null, string recordType = "Person") =>
        new(ProfileKey.Of("DJ:" + key), Gender.Male, names, [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], links ?? [], null, [], [], docs, RecordType: recordType);

    private static readonly ProfileIndex Index = new(
    [
        Profile("1", ["鐘仁聲", "Jong Jen-Sheng", "Zhong Ren-Sheng"]),
        Profile("2", ["張文華", "Chang Wen-Hua"]),
        Profile("3", ["張文成", "Chang Wen-Cheng"]),
        Profile("4", ["Nguyễn Thị Hồng Nhung"]),
    ]);

    [Fact]
    public void Exact_alias_after_variant_folding_ranks_first_and_counts_once_per_profile()
    {
        var hits = Index.Search("鍾仁聲");
        Assert.Equal(("DJ:1", ProfileIndex.ExactAlias), (hits[0].ProfileKey.ToString(), hits[0].Route));
        Assert.Equal(hits.Count, hits.Select(h => h.ProfileKey).Distinct().Count()); // by Profile, not alias row
    }

    [Fact]
    public void Bm25_and_ngram_rank_the_closer_name_first_and_top_n_caps_profiles()
    {
        var hits = Index.Search("張文華先生");
        Assert.Equal(["DJ:2", "DJ:3"], hits.Take(2).Select(h => h.ProfileKey.ToString())); // 張文華 shares more characters than 張文成
        Assert.Single(Index.Search("張文華先生", top: 1));
        Assert.Equal(Index.Search("張文華先生", top: 100), Index.Search("張文華先生", top: int.MaxValue)); // an unbounded top returns every match
        Assert.All(hits, h => Assert.Equal(RetrievalMode.IndexSearch, h.Mode));
    }

    [Fact]
    public void Profiles_merge_on_a_shared_document_or_a_recorded_link_never_on_name()
    {
        var id = new Document("TW_NATIONAL_ID", "A123456789", "TW");
        var groups = ProfileMerge.Group(
        [
            Profile("1", ["王建宏"], [id]),
            Profile("2", ["Wang Chien-Hung"], [id]),
            Profile("3", ["王建宏"]),                                                     // same name only: stays apart
            Profile("4", ["林美玲"], links: [new ProfileRelationship(new("5"),"林美玲", "Same As")]),
            Profile("5", ["Lin Mei-Ling"]),
        ]);
        Assert.Equal(2, groups.Count);
        Assert.Contains(groups, g => g.ProfileKeys.Select(k => k.ToString()).SequenceEqual(["DJ:1", "DJ:2"]) && g.Basis.SequenceEqual([ProfileMerge.SharedDocument]));
        Assert.Contains(groups, g => g.ProfileKeys.Select(k => k.ToString()).SequenceEqual(["DJ:4", "DJ:5"]) && g.Basis.SequenceEqual([ProfileMerge.SourceLink]));
    }
}
