using Aml.Core.Cases;
using Aml.Core.Identity;
using Aml.Core.Retrieval;
using Aml.Core.Screening;
using Aml.Core.Shared;
using Aml.Core.Subjects;
using Aml.Infra.Txt;

namespace Aml.Tests.Unit.Retrieval;

/// <summary>List index, Profile merging, the Fellegi-Sunter calibration weight and entity evidence.</summary>
public class RetrievalAndScoringTests
{
    private static SourceProfile Profile(string key, string[] names, IReadOnlyList<Document>? docs = null,
        IReadOnlyList<ProfileRelationship>? links = null, string recordType = "Person") =>
        new("DJ:" + key, Gender.Male, names, [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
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
        Assert.Equal(("DJ:1", ProfileIndex.ExactAlias), (hits[0].ProfileKey, hits[0].Route));
        Assert.Equal(hits.Count, hits.Select(h => h.ProfileKey).Distinct().Count()); // by Profile, not alias row
    }

    [Fact]
    public void Diacritic_free_and_reordered_names_find_the_profile()
    {
        Assert.Equal("DJ:4", Index.Search("NGUYEN THI HONG NHUNG")[0].ProfileKey);
        Assert.Equal("DJ:2", Index.Search("Wen-Hua Chang")[0].ProfileKey);
    }

    [Fact]
    public void Bm25_and_ngram_rank_the_closer_name_first_and_top_n_caps_profiles()
    {
        var hits = Index.Search("張文華先生");
        Assert.Equal(["DJ:2", "DJ:3"], hits.Take(2).Select(h => h.ProfileKey)); // 張文華 shares more characters than 張文成
        Assert.Single(Index.Search("張文華先生", top: 1));
        Assert.Equal(Index.Search("張文華先生", top: 100), Index.Search("張文華先生", top: int.MaxValue)); // an unbounded top returns every match
        Assert.All(hits, h => Assert.Equal(RetrievalMode.IndexSearch, h.Mode));
    }

    [Fact]
    public void A_search_scored_in_parallel_ranks_by_score_then_name_the_same_every_time()
    {
        // Every alias shares the surname 陳, so the query reaches all 6000 and takes the parallel path.
        var index = new ProfileIndex(Enumerable.Range(0, 6000)
            .Select(i => Profile($"{i}", [$"陳{(char)('一' + i % 50)}{(char)('一' + i / 50 % 50)}"])).ToList());
        var first = index.Search("陳一明", 25);
        Assert.Equal(25, first.Count);
        Assert.Equal(first.OrderByDescending(c => c.Score).ThenBy(c => c.MatchedName, StringComparer.Ordinal).ThenBy(c => c.ProfileKey, StringComparer.Ordinal), first);
        for (var run = 0; run < 5; run++) Assert.Equal(first, index.Search("陳一明", 25));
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
            Profile("4", ["林美玲"], links: [new ProfileRelationship("5", "林美玲", "Same As")]),
            Profile("5", ["Lin Mei-Ling"]),
        ]);
        Assert.Equal(2, groups.Count);
        Assert.Contains(groups, g => g.ProfileKeys.SequenceEqual(["DJ:1", "DJ:2"]) && g.Basis.SequenceEqual([ProfileMerge.SharedDocument]));
        Assert.Contains(groups, g => g.ProfileKeys.SequenceEqual(["DJ:4", "DJ:5"]) && g.Basis.SequenceEqual([ProfileMerge.SourceLink]));
    }

    [Fact]
    public void Fellegi_sunter_weights_follow_the_trained_default_set_and_weigh_prerequisites()
    {
        var gc11 = CaseAnalyzer.Analyze(TxtCaseReader.Read(GoldenCases.GoldenCaseTests.Folder("GC-11")), TestDates.AsOf).Hits[0].Identity;
        var weight = gc11.MatchWeight!;
        // name, gender and nationality EXACT, a year-precision DOB: nothing else weighs
        Assert.Equal(["NAME:EXACT", "GENDER:EXACT", "NATIONALITY:EXACT", "DATE_OF_BIRTH:YEAR"], weight.Terms.Select(t => t.Level));
        Assert.Equal("fs-synthetic-2-t1", weight.ParameterVersion);
        // The trained set has no NATIONALITY:EXACT: listed unweighted.
        var nationality = Assert.Single(weight.Terms, t => t.Level == "NATIONALITY:EXACT");
        Assert.Equal((null, 0.0), (nationality.M, nationality.Weight));
        // fs-synthetic-2 DOB YEAR m 0.41332212649716327, u 0.02150308707685757 times two Profile DOBs: 3.265
        Assert.Equal(Math.Log2(0.41332212649716327 / (0.02150308707685757 * 2)), Assert.Single(weight.Terms, t => t.Level == "DATE_OF_BIRTH:YEAR").Weight, 9);

        var conflict = FellegiSunter.Weigh(new Dictionary<EvidenceGroup, Evidence>
        {
            [EvidenceGroup.Document] = new(EvidenceGroup.Document, Direction.Conflict, ComparisonStatus.Conflict),
        }, Customer(), Profile("1", ["Chang Wen-hua"]));
        Assert.True(conflict.Total < 0);
    }

    private static ScreenedSubject Customer() => new(SubjectRole.Customer, null, ["Chang Wen-hua"], null, null, [], null, null, null, null, [], []);

    [Fact]
    public void A_score_sums_the_weights_of_every_group_compared()
    {
        var evidence = new Dictionary<EvidenceGroup, Evidence>
        {
            [EvidenceGroup.Name] = new(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Exact),
            [EvidenceGroup.Gender] = new(EvidenceGroup.Gender, Direction.Prerequisite, ComparisonStatus.Conflict),
            [EvidenceGroup.Nationality] = new(EvidenceGroup.Nationality, Direction.Prerequisite, ComparisonStatus.Exact),
            [EvidenceGroup.DateOfBirth] = new(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Exact, Strength.Medium),
            [EvidenceGroup.Document] = new(EvidenceGroup.Document, Direction.Conflict, ComparisonStatus.Conflict),
            [EvidenceGroup.Address] = new(EvidenceGroup.Address, Direction.Neutral, ComparisonStatus.Uncertain),
        };
        // The default set fs-synthetic-2-t1 holds the trained fs-synthetic-2 table: NATIONALITY:EXACT and DATE_OF_BIRTH:MONTH are not in it (0).
        var expected =
            Math.Log2(0.7840165721761884 / 0.2805881848580983)        // NAME:EXACT: 1.482
            + Math.Log2(0.004346926102256262 / 0.13647381178206344)   // GENDER:DIFFERENT: −4.972
            + Math.Log2(0.5174506828528073 / 0.9956803455723542);     // DOCUMENT:DIFFERENT: −0.944
        var score = FellegiSunter.Weigh(evidence, Customer(), Profile("1", ["Chang Wen-hua"]));
        Assert.Equal(5, score.Terms.Count);
        Assert.Equal(expected, score.Total, 9);
        Assert.Equal(-4.434, score.Total, 3);
    }

    [Fact]
    public void Recall_at_k_counts_the_queries_whose_profile_is_in_the_first_k()
    {
        // 張文華先生 ranks DJ:2 first and DJ:3 second.
        Assert.Equal(0.5, Index.RecallAtK([("張文華先生", "2"), ("張文華先生", "3")], 1));
        Assert.Equal(1.0, Index.RecallAtK([("張文華先生", "2"), ("張文華先生", "3")], 2));
        Assert.Equal(0, Index.RecallAtK([], 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => Index.RecallAtK([], 0));
    }

    private static ScreenedSubject Company(string taxId) =>
        new(SubjectRole.Customer, null, ["恆遠實業股份有限公司"], null, null, ["TW"], null, null,
            new FieldValue(taxId, ValueState.Present), null, [], [], PartyType: "法人");

    [Theory]
    [InlineData("24536817", 2, IdentityDecision.ProbableMatch, ReasonCodes.EntityIdentifierAgreement)]
    [InlineData("86427531", 1, IdentityDecision.Review, ReasonCodes.EntityIdentifierConflict)]
    public void Entity_registration_number_decides_entity_records(string taxId, int row, IdentityDecision decision, string code)
    {
        var entity = Profile("9", ["恆遠實業股份有限公司"], [new Document("REGISTRATION_NUMBER", "24536817", "TW")], recordType: "Entity");
        var id = IdentityDecisionPolicy.Decide(Company(taxId), entity);
        Assert.Equal((row, decision, code), (id.Stage3Row, id.Decision, id.ReasonCodes[0]));
    }

    [Fact]
    public void A_natural_person_is_never_compared_with_an_entity_record()
    {
        var entity = Profile("9", ["恆遠實業股份有限公司"], [new Document("REGISTRATION_NUMBER", "12345678", "TW")], recordType: "Entity");
        var person = Company("12345678") with { PartyType = "個人" };
        Assert.Equal([ReasonCodes.NonPersonSubjectReview], IdentityDecisionPolicy.Decide(person, entity).ReasonCodes);
    }

    [Fact]
    public void Vessel_imo_number_is_compared_without_a_country()
    {
        var vessel = Profile("8", ["OCEAN STAR"], [new Document("IMO_NUMBER", "IMO 9123456", null)], recordType: "Vessel");
        var owner = Company("00000000") with { Document = new Document("IMO_NUMBER", "IMO9123456", "PA") };
        Assert.Equal(IdentityDecision.ProbableMatch, IdentityDecisionPolicy.Decide(owner, vessel).Decision);
    }
}
