using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization.NameForms;
using static Aml.Core.PartiesAndLists.Retrieval.ProfileIndex;
using static Aml.Tests.ProfileIndexInputs;

namespace Aml.Tests.Unit.PartiesAndLists;

[Unit(typeof(ProfileIndex), typeof(ListSearch))]
public class ProfileIndexCandidateTests
{
    private const string LongName = "鼎盛資產管理股份有限公司";

    private static readonly ProfileIndex People = new(
        [Keyed("D", "Chang Wen-hua").Holding(TaiwanId), Keyed("G", "張文民").Holding(TaiwanId), Keyed("E", "張文華"), Keyed("R", "章文華"), Keyed("F", "張文成")]);

    [Fact]
    public void A_cases_candidates_are_the_document_then_exact_then_reading_matches_each_once_and_never_the_fused_rest()
    {
        var hits = People.Candidates(["張文華"], [new PartyIdentification("TW_NATIONAL_ID", "A123456789")]);
        Assert.Equal([("DJ:D", ProfileIndex.Document, "Chang Wen-hua"), ("DJ:G", ProfileIndex.Document, "張文民"), ("DJ:E", ExactAlias, "張文華"), ("DJ:R", Reading, "章文華")], hits.Named());
        Assert.All(hits, h => Assert.Equal((RetrievalMode.IndexSearch, false, 1.0), (h.Mode, h.Truncated, h.Score)));
    }

    [Fact]
    public void Without_a_document_a_cases_candidates_are_the_name_tiers_over_all_its_names()
    {
        Assert.Equal([("DJ:E", ExactAlias), ("DJ:D", Reading), ("DJ:R", Reading)], People.Candidates(["張文華", "  "], []).Routes());
        Assert.Empty(People.Candidates([], []));
    }

    [Theory]
    [InlineData("Maria Jose Garcia Lopez", "Garcia Lopez, Maria Jose", ExactAlias)]
    [InlineData("WENHUACHANG", "Chang Wen-hua", ExactAlias)]
    [InlineData("臺北一〇一投資", "臺北一〇一投資", ExactAlias)]
    [InlineData("張Ó華", "張Ó華", ExactAlias)]
    [InlineData("陳Ô", "陳Ô", ExactAlias)]
    [InlineData("朱志傑", "Chih-Chieh Chu", Reading)]
    [InlineData("Qu Quan Zhuan", "Chuan Chuan Chu", Reading)]
    [InlineData("SHAN HUOZHUO", "單和著", Reading)]
    public void A_name_the_comparison_accepts_is_a_candidate(string searched, string listed, string route) =>
        Assert.Equal([("DJ:1", route)], Index(listed, "林美玲").Candidates([searched], []).Routes());

    [Theory]
    [InlineData("臺北一〇一投資", ComparisonStatus.Partial)]
    [InlineData("張Ó華", ComparisonStatus.Exact)]
    [InlineData("陳Ô", ComparisonStatus.Exact)]
    public void An_accented_letter_is_no_mask_and_has_an_exact_key_and_the_ideographic_zero_is_one(string name, ComparisonStatus status)
    {
        Assert.Equal(status, NameComparison.CompareNames([name], [name]).Status);
        Assert.Equal(status == ComparisonStatus.Exact, NameComparison.ExactKeys(name).Any());
    }

    [Theory]
    [InlineData("張○華")]
    [InlineData("張?華")]
    public void A_masked_name_enters_neither_tier_on_either_side(string masked)
    {
        var index = Index("張文華", "張華", masked);
        Assert.Empty(index.Candidates([masked], []));
        Assert.DoesNotContain("DJ:3", index.Candidates(["張華"], []).Keys());
        Assert.DoesNotContain(index.Search(masked), h => h.Route is ExactAlias or Reading);
    }

    [Theory]
    [InlineData("Chang Wen○", "Zhang Wen")]
    [InlineData("Zhang Wen", "Chang Wen○")]
    public void A_masked_latin_name_has_no_reading_match_on_either_side(string searched, string listed)
    {
        Assert.DoesNotContain(Index(listed).Search(searched), h => h.Route is ExactAlias or Reading);
        Assert.Empty(Index(listed).Candidates([searched], []));
    }

    [Theory]
    [InlineData("LEE", "LI")]
    [InlineData("LEE WEN CHEN PAO", "CHEN BAO LI WEN")]
    public void A_shared_reading_the_comparison_rejects_is_no_candidate(string searched, string listed)
    {
        var (status, detail) = NameComparison.CompareNames([searched], [listed]);
        Assert.Equal((ComparisonStatus.Partial, false), (status, detail == Findings.RomanizationVariant));
        Assert.Empty(Index(listed).Candidates([searched], []));
    }

    private static SourceProfile Organisation(string key, params string[] names) => Keyed(key, names) with { Gender = null, RecordType = "Entity" };

    private static readonly ProfileIndex Organisations = new(
    [
        Organisation("O1", LongName),
        Organisation("O2", "鼎盛資產管理有限公司台中分公司", "鼎盛資產管理有限公司"),
        Organisation("O3", "Dingsheng Asset Management Co., Ltd."),
        Organisation("O4", "宏遠投資股份有限公司"),
        Organisation("O5", "鼎盛"),
        Organisation("O6", "鼎盛華股份有限公司"),
        Keyed("P1", "鼎盛資產管理有限公司"),
        Organisation("V1", "鼎盛資產管理有限公司") with { RecordType = "Vessel" },
    ]);

    private static readonly string[] Dingsheng = [LongName, "Dingsheng Asset Management Ltd"];

    private static IReadOnlyList<RetrievedCandidate> CaseSearch(string partyType)
    {
        var s = PairInputs.Customer(Dingsheng) with { Gender = null, DateOfBirth = null, PartyType = partyType };
        return ListSearch.Candidates(Organisations, s, IdentityDecisionPolicy.SearchIdentifications(s));
    }

    [Fact]
    public void A_legal_person_finds_organisation_records_by_stem_after_the_other_routes_and_never_a_person_or_vessel_record()
    {
        var hits = CaseSearch("法人");
        Assert.Equal([("DJ:O1", ExactAlias, LongName), ("DJ:O3", OrganisationStem, "Dingsheng Asset Management Co., Ltd."), ("DJ:O2", OrganisationStem, "鼎盛資產管理有限公司")], hits.Named());
        Assert.All(hits, h => Assert.Equal((RetrievalMode.IndexSearch, false, 1.0), (h.Mode, h.Truncated, h.Score)));
    }

    [Fact]
    public void A_natural_person_beside_a_same_stem_organisation_gets_no_stem_candidate()
    {
        Assert.Equal(["DJ:O1"], CaseSearch("個人").Keys());
        Assert.Equal(["DJ:O1"], Organisations.Candidates(Dingsheng, []).Keys());
    }

    [Theory]
    [InlineData("鼎盛華有限公司")]
    [InlineData("鼎盛有限公司")]
    [InlineData("鼎盛○○管理股份有限公司")]
    public void A_short_stem_or_a_masked_name_finds_no_organisation(string name) => Assert.Empty(Organisations.Candidates([name], [], organisations: true));

    [Theory]
    [InlineData(MaxCandidates + 1, true)]
    [InlineData(MaxCandidates, false)]
    public void The_stem_route_returns_at_most_max_candidates_and_the_snapshot_says_when_it_cut(int records, bool truncated)
    {
        var index = new ProfileIndex(Enumerable.Range(0, records).Select(i => Organisation($"{i:D3}", $"鼎盛資產管理有限公司{i:D3}營業處")));
        var hits = index.Candidates([LongName], [], organisations: true);
        Assert.Equal(Enumerable.Range(0, MaxCandidates).Select(i => $"DJ:{i:D3}"), hits.Keys());
        Assert.All(hits, h => Assert.Equal((OrganisationStem, truncated), (h.Route, h.Truncated)));
        Assert.All(ListSearch.Read(ListSearch.Write(ListSearch.Of(1, hits))).Candidates, c => Assert.Equal(truncated, c.Truncated));
    }

    private static readonly ProfileIndex Identified = new(
    [
        Keyed("P", "Chang Wen-hua", "張文華").Holding(Passport),
        Keyed("B", "張文華").Holding(TaiwanId),
        Keyed("A", "Chang Wen-hua").Holding(TaiwanId, new("PASSPORT", "-", "TW")),
        Keyed("S", "張文成").Holding(new PartyIdentification("PASSPORT", "A12", "TW")),
        Keyed("9", "福爾摩沙貿易有限公司").Holding(new PartyIdentification("REGISTRATION_NUMBER", "24536817", "TW")),
    ]);

    [Fact]
    public void A_document_finds_the_profile_holding_the_same_type_country_and_number() =>
        Assert.Equal([new RetrievedCandidate(new("P"), ProfileKey.Of("DJ:P"), "Chang Wen-hua", ProfileIndex.Document, 1, RetrievalMode.IndexSearch)], Identified.ByIdentification(Passport));

    [Theory]
    [InlineData("TW_NATIONAL_ID", "A123456789", null, "DJ:A,DJ:B")]
    [InlineData("REGISTRATION_NUMBER", "24536817", "TW", "DJ:9")]
    [InlineData("ARC", "P12345678", "TW", "")]
    [InlineData("PASSPORT", "P12345678", "US", "")]
    [InlineData("PASSPORT", "A12", "TW", "")]
    public void Only_a_comparable_number_of_the_same_kind_finds_its_profiles_in_profile_key_order(string type, string number, string? country, string keys)
    {
        var identification = new PartyIdentification(type, number, country);
        Assert.Equal(keys, string.Join(",", Identified.ByIdentification(identification).Keys()));
        Assert.Equal(keys, string.Join(",", Identified.Candidates(["Formosa Trading Co."], [identification]).Keys()));
    }
}
