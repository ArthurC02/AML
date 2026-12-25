using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Tests.Unit.PartiesAndLists;

[Unit(typeof(ProfileIndex), typeof(ProfileMerge))]
public class ProfileIndexTests
{
    private static SourceProfile Profile(string key, string[] names, Gender? gender = Gender.Male, IReadOnlyList<Document>? docs = null,
        IReadOnlyList<ProfileRelationship>? links = null, IReadOnlyList<PartialDate>? dobs = null) =>
        new(ProfileKey.Of("DJ:" + key), gender, names, dobs ?? [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], links ?? [], null, [], [], docs);

    private static readonly Document Id = new("TW_NATIONAL_ID", "A123456789", "TW");

    [Fact]
    public void Search_rejects_a_negative_top_and_an_unbounded_one_returns_every_match()
    {
        var index = new ProfileIndex(SameSurnameCrowd());
        Assert.Throws<ArgumentOutOfRangeException>(() => index.Search("張文華", -1));
        Assert.Equal(index.Search("張文華", top: 100), index.Search("張文華", top: int.MaxValue));
    }

    [Fact]
    public void Profiles_merge_on_a_shared_document_or_a_recorded_link_never_on_name()
    {
        var groups = ProfileMerge.Group(
        [
            Profile("1", ["王建宏"], docs: [Id]),
            Profile("2", ["Wang Chien-Hung"], docs: [Id]),
            Profile("3", ["王建宏"]),
            Profile("4", ["林美玲"], links: [new ProfileRelationship(new("5"), "林美玲", "Same As")]),
            Profile("5", ["Lin Mei-Ling"]),
        ]);
        Assert.Equal(2, groups.Count);
        Assert.Contains(groups, g => g.ProfileKeys.Select(k => k.ToString()).SequenceEqual(["DJ:1", "DJ:2"]) && g.Basis.SequenceEqual([ProfileMerge.SharedDocument]));
        Assert.Contains(groups, g => g.ProfileKeys.Select(k => k.ToString()).SequenceEqual(["DJ:4", "DJ:5"]) && g.Basis.SequenceEqual([ProfileMerge.SourceLink]));
    }

    [Fact]
    public void Placeholder_short_repeated_or_unqualified_document_numbers_never_merge()
    {
        foreach (var doc in new Document[]
                 {
                     new("PASSPORT", "-", "TW"), new("PASSPORT", "A12", "TW"), new("PASSPORT", "00000000", "TW"),
                     new("PASSPORT", "P12345678", null), new(null, "P12345678", "US"),
                 })
            Assert.Empty(ProfileMerge.Group([Profile("1", ["甲"], docs: [doc]), Profile("2", ["乙"], docs: [doc]), Profile("3", ["丙"], docs: [doc])]));
    }

    [Fact]
    public void A_conflicting_member_reached_through_another_profile_is_refused_and_recorded()
    {
        var result = ProfileMerge.Resolve(
        [
            Profile("A", ["王建宏"], Gender.Male, docs: [Id]),
            Profile("B", ["Wang Chien-Hung"], null, docs: [Id], links: [new ProfileRelationship(new("C"), "王建宏", "Same As")]),
            Profile("C", ["王建紅"], Gender.Female),
        ]);
        Assert.Empty(result.Groups);
        Assert.Equal(
            [
                new MergeEdge(ProfileKey.Of("DJ:A"), ProfileKey.Of("DJ:B"), ProfileMerge.SharedDocument, "TW_NATIONAL_ID|TW|A123456789", "MERGE_GENDER_CONFLICT(DJ:A,DJ:C)"),
                new MergeEdge(ProfileKey.Of("DJ:B"), ProfileKey.Of("DJ:C"), ProfileMerge.SourceLink, null, "MERGE_GENDER_CONFLICT(DJ:A,DJ:C)"),
            ], result.Rejected);
    }

    [Fact]
    public void Contradicting_dobs_refuse_a_merge_while_a_coarser_agreeing_dob_does_not()
    {
        var refused = ProfileMerge.Resolve([Profile("1", ["甲"], docs: [Id], dobs: [new(1970)]), Profile("2", ["乙"], docs: [Id], dobs: [new(1980, 1, 2)])]);
        Assert.Empty(refused.Groups);
        Assert.Equal("MERGE_DOB_CONFLICT(DJ:1,DJ:2)", Assert.Single(refused.Rejected).Conflict);

        var merged = ProfileMerge.Group([Profile("1", ["甲"], docs: [Id], dobs: [new(1970)]), Profile("2", ["乙"], docs: [Id], dobs: [new(1970, 5, 1)])]);
        Assert.Equal(["DJ:1", "DJ:2"], Assert.Single(merged).ProfileKeys.Select(k => k.ToString()));
        Assert.Equal([new ProfileId("1"), new ProfileId("2")], merged[0].ProfileIds);
    }

    [Fact]
    public void A_group_over_ten_members_merges_nothing_and_self_links_record_no_basis()
    {
        Assert.Empty(ProfileMerge.Group([Profile("1", ["甲"], links: [new ProfileRelationship(new("1"), "甲", "Same As")])]));

        var ten = Assert.Single(ProfileMerge.Group(Enumerable.Range(1, 10).Select(i => Profile($"{i:D2}", ["甲"], docs: [Id]))));
        Assert.Equal(9, ten.Edges.Count);
        var eleven = ProfileMerge.Resolve(Enumerable.Range(1, 11).Select(i => Profile($"{i:D2}", ["甲"], docs: [Id])));
        Assert.Empty(eleven.Groups);
        Assert.Equal(Enumerable.Repeat(ProfileMerge.OversizedGroup, 10), eleven.Rejected.Select(e => e.Conflict));
    }

    public static readonly TheoryData<string, Document, Document, string?> MergeKeys = new()
    {
        { "invalid Taiwan check digit", new("TW_NATIONAL_ID", "A123456780", "TW"), new("TW_NATIONAL_ID", "A123456780", "TW"), null },
        { "ambiguous issuing country", new("PASSPORT", "P12345678", "TW") { IssuingCountryAmbiguous = true }, new("PASSPORT", "P12345678", "TW") { IssuingCountryAmbiguous = true }, null },
        { "unrecognised jurisdiction", new("PASSPORT", "P12345678", "BVI"), new("PASSPORT", "P12345678", "BVI"), null },
        { "type case and country spelling", new("passport", "P12345678", "Taiwan"), new("PASSPORT", "P12345678", "TW"), "PASSPORT|TW|P12345678" },
        { "IMO number across flags", new("IMO_NUMBER", "IMO 9123456", "PA"), new("IMO_NUMBER", "9123456", "LR"), "IMO_NUMBER||9123456" },
    };

    [Theory]
    [MemberData(nameof(MergeKeys))]
    public void Profiles_merge_on_a_document_exactly_when_the_direct_document_match_compares_them_equal(string _, Document a, Document b, string? key)
    {
        var groups = ProfileMerge.Resolve([Profile("1", ["甲"], docs: [a]), Profile("2", ["乙"], docs: [b])]).Groups;
        Assert.Equal(key, groups.SingleOrDefault()?.Edges.Single().DocumentKey);
    }

    [Fact]
    public void A_variant_found_only_by_ngram_is_not_pushed_out_by_ten_bm25_hits_on_a_shared_given_name()
    {
        string[] others =
        [
            "Mohammed Hassan", "Mohammed Ali", "Mohammed Karim", "Mohammed Saleh", "Mohammed Yousef",
            "Mohammed bin Abdulrahman Al Saud", "Mohammed Abdulaziz Al Thani", "Mohammed Ibrahim Al Mansouri",
            "Mohammed Khalifa bin Zayed Al Nahyan", "Mohammed Abdullah Al Faisal",
        ];
        var index = new ProfileIndex(others.Select((n, i) => Profile($"M{i}", [n])).Append(Profile("T", ["Mohamed Alrashid"])));
        var hits = index.Search("Mohammed Al-Rashid");
        Assert.Contains(hits, h => h.ProfileKey.ToString() == "DJ:T");
        Assert.Equal(10, hits.Count);
        Assert.All(hits, h => Assert.True(h.Truncated));
    }

    [Fact]
    public void Exact_matches_are_never_cut_and_the_overflow_is_marked()
    {
        var index = new ProfileIndex(Enumerable.Range(1, 12).Select(i => Profile($"{i:D2}", ["張文華"])).Append(Profile("X", ["張文成"])));
        var hits = index.Search("張文華", top: 10);
        Assert.Equal(12, hits.Count);
        Assert.All(hits, h => Assert.Equal((ProfileIndex.ExactAlias, true), (h.Route, h.Truncated)));

        var few = index.Search("張文成", top: 20);
        Assert.Equal("DJ:X", few[0].ProfileKey.ToString());
        Assert.All(few, h => Assert.False(h.Truncated));
    }

    [Fact]
    public void An_empty_query_key_returns_nothing_and_empty_aliases_are_not_indexed()
    {
        var index = new ProfileIndex([Profile("1", ["-", "張文華"]), Profile("2", ["—"])]);
        Assert.Empty(index.Search("---"));
        Assert.Empty(index.Search("  "));
        Assert.DoesNotContain(index.Search("張文成"), h => h.MatchedName is "-" or "—");
    }

    [Theory]
    [InlineData("王偉", "王瑋")]
    [InlineData("黃明", "黃𥕢明")]
    public void One_differing_character_in_a_short_chinese_name_still_reaches_the_ngram_floor(string query, string alias)
    {
        Assert.True(RetrievalMeasures.NGramScore(query, alias) >= ProfileIndex.NGramFloorCjk);
        var index = new ProfileIndex([Profile("1", [alias]), Profile("2", ["林美玲"])]);
        Assert.Equal("DJ:1", Assert.Single(index.Search(query)).ProfileKey.ToString());
    }

    [Fact]
    public void A_name_with_the_ideographic_zero_stays_in_the_exact_tier()
    {
        var index = new ProfileIndex([Profile("1", ["臺北一〇一投資"]), Profile("2", ["林美玲"])]);
        var hit = Assert.Single(index.Candidates(["臺北一〇一投資"], []));
        Assert.Equal(("DJ:1", ProfileIndex.ExactAlias), (hit.ProfileKey.ToString(), hit.Route));
        Assert.Equal(ComparisonStatus.Partial, NameComparison.CompareNames(["臺北一〇一投資"], ["臺北一〇一投資"]).Status);
    }

    [Fact]
    public void Output_order_does_not_depend_on_input_row_order()
    {
        var profiles = LabelledIndexProfiles();
        var forward = new ProfileIndex(profiles);
        var backward = new ProfileIndex(Enumerable.Reverse(profiles));
        foreach (var query in new[] { "張文華", "Chen Wei", "王偉", "Mohammed", "林" })
            Assert.Equal(forward.Search(query), backward.Search(query));

        var tie = new ProfileIndex([Profile("9", ["Lee Bo"]), Profile("1", ["Lee Al"])]).Search("Lee Xu");
        Assert.Equal(["Lee Al", "Lee Bo"], tie.Select(h => h.MatchedName));
    }

    [Fact]
    public void A_profile_reached_by_reading_key_ranks_between_the_exact_tier_and_the_fused_rest()
    {
        var index = new ProfileIndex([Profile("E", ["張文華"]), Profile("G", ["張文民"]), Profile("R", ["Chang Wen-Hua"])]);
        var hits = index.Search("張文華");
        Assert.Equal(
            [("DJ:E", ProfileIndex.ExactAlias, 1.0), ("DJ:R", ProfileIndex.Reading, 1.0), ("DJ:G", ProfileIndex.Bm25, 2.0 / 61)],
            hits.Select(h => (h.ProfileKey.ToString(), h.Route, h.Score)));
    }

    private static IEnumerable<SourceProfile> SameSurnameCrowd()
    {
        string[] chinese = ["文成", "文強", "文民", "文德", "文明", "文宏", "偉華", "振華", "建華", "中華", "國華", "明華", "家豪", "志明", "建宏", "美玲"];
        string[] latin = ["Wen-cheng", "Wen-chiang", "Wen-min", "Wen-te", "Wen-ming", "Wen-hung", "Wei-hua", "Chen-hua", "Chien-hua",
            "Chung-hua", "Kuo-hua", "Ming-hua", "Chia-hao", "Chih-ming", "Chien-hung", "Mei-ling"];
        return chinese.Select((g, i) => Profile($"C{i:D2}", ["張" + g])).Concat(latin.Select((g, i) => Profile($"L{i:D2}", ["Chang " + g])));
    }

    [Theory]
    [InlineData("張文華", "Chang Wen-hua")]
    [InlineData("Chang Wen-hua", "張文華")]
    [InlineData("Zhang Wenhua", "Chang Wen-hua")]
    public void A_whole_name_reading_match_comes_before_every_same_surname_name_however_crowded(string query, string listName)
    {
        var index = new ProfileIndex(SameSurnameCrowd().Append(Profile("T", [listName])));
        var hits = index.Search(query, top: 3);
        Assert.Equal(3, hits.Count);
        Assert.Equal(("DJ:T", ProfileIndex.Reading, listName, 1.0), (hits[0].ProfileKey.ToString(), hits[0].Route, hits[0].MatchedName, hits[0].Score));
        Assert.All(hits.Skip(1), h => Assert.Contains(h.Route, new[] { ProfileIndex.Bm25, ProfileIndex.NGram }));
        Assert.All(hits, h => Assert.True(h.Truncated));
    }

    [Fact]
    public void A_profile_with_an_exact_and_a_reading_alias_appears_once_as_exact()
    {
        var hit = Assert.Single(new ProfileIndex([Profile("1", ["張文華", "Chang Wen-hua"])]).Search("張文華"));
        Assert.Equal(("DJ:1", ProfileIndex.ExactAlias, "張文華"), (hit.ProfileKey.ToString(), hit.Route, hit.MatchedName));
    }

    [Fact]
    public void The_reading_tier_is_never_cut_by_top()
    {
        string[] homophones = ["Chang Wen-hua", "張文樺", "張聞華", "章文華", "漳文華"];
        var index = new ProfileIndex(homophones.Select((n, i) => Profile($"{i}", [n])).Append(Profile("X", ["張文成"])));

        var cut = index.Search("張文華", top: 2);
        Assert.Equal(homophones.Order(StringComparer.Ordinal), cut.Select(h => h.MatchedName));
        Assert.All(cut, h => Assert.Equal((ProfileIndex.Reading, true), (h.Route, h.Truncated)));

        var all = index.Search("張文華", top: 10);
        Assert.Equal(6, all.Count);
        Assert.Equal(("DJ:X", ProfileIndex.Bm25), (all[5].ProfileKey.ToString(), all[5].Route));
        Assert.All(all, h => Assert.False(h.Truncated));
    }

    [Fact]
    public void Several_name_forms_search_as_one_with_each_profile_once()
    {
        var index = new ProfileIndex(
        [
            Profile("A", ["David Chang"]), Profile("B", ["Chang Wen-hua"]), Profile("C", ["張文華", "David Chang"]),
            Profile("D", ["Chang Wen-hua", "David Chang"]),
        ]);
        var hits = index.Search(["張文華", "DAVID CHANG"]);
        Assert.Equal(
            [("DJ:A", ProfileIndex.ExactAlias, "David Chang"), ("DJ:C", ProfileIndex.ExactAlias, "David Chang"),
             ("DJ:D", ProfileIndex.ExactAlias, "David Chang"), ("DJ:B", ProfileIndex.Reading, "Chang Wen-hua")],
            hits.Select(h => (h.ProfileKey.ToString(), h.Route, h.MatchedName)));
    }

    [Fact]
    public void Blank_name_forms_are_ignored_and_one_name_searches_as_the_single_name_overload()
    {
        var index = new ProfileIndex(SameSurnameCrowd().Append(Profile("T", ["Chang Wen-hua"])));
        Assert.Empty(index.Search(["", "  ", "---"]));
        Assert.Equal(index.Search("張文華", 5), index.Search(["", "張文華"], 5));
    }

    [Fact]
    public void A_name_without_reading_keys_still_returns_its_exact_and_fused_results()
    {
        const string unread = "張華";
        Assert.Empty(Romanization.ReadingKeys(unread));
        var hits = new ProfileIndex([Profile("X", [unread]), Profile("Y", ["張明"])]).Search(unread);
        Assert.Equal([("DJ:X", ProfileIndex.ExactAlias), ("DJ:Y", ProfileIndex.Bm25)], hits.Select(h => (h.ProfileKey.ToString(), h.Route)));
    }

    private static ProfileIndex CandidateIndex() => new(
    [
        Profile("D", ["Chang Wen-hua"], docs: [Id]),
        Profile("G", ["張文民"], docs: [Id]),
        Profile("E", ["張文華"]),
        Profile("R", ["章文華"]),
        Profile("F", ["張文成"]),
    ]);

    [Fact]
    public void A_cases_candidates_are_the_document_then_exact_then_reading_matches_each_once_and_never_the_fused_rest()
    {
        var hits = CandidateIndex().Candidates(["張文華"], [new Document("TW_NATIONAL_ID", "A123456789")]);
        Assert.Equal(
            [("DJ:D", ProfileIndex.Document, "Chang Wen-hua"), ("DJ:G", ProfileIndex.Document, "張文民"), ("DJ:E", ProfileIndex.ExactAlias, "張文華"),
             ("DJ:R", ProfileIndex.Reading, "章文華")],
            hits.Select(h => (h.ProfileKey.ToString(), h.Route, h.MatchedName)));
        Assert.All(hits, h => Assert.Equal((RetrievalMode.IndexSearch, false, 1.0), (h.Mode, h.Truncated, h.Score)));
    }

    [Fact]
    public void Without_a_document_a_cases_candidates_are_the_name_tiers_over_all_its_names()
    {
        var hits = CandidateIndex().Candidates(["張文華", "  "], []);
        Assert.Equal(
            [("DJ:E", ProfileIndex.ExactAlias), ("DJ:D", ProfileIndex.Reading), ("DJ:R", ProfileIndex.Reading)],
            hits.Select(h => (h.ProfileKey.ToString(), h.Route)));
        Assert.Empty(CandidateIndex().Candidates([], []));
    }

    private static SourceProfile Organisation(string key, string[] names, string recordType = "Entity") => Profile(key, names, gender: null) with { RecordType = recordType };

    private static ProfileIndex OrganisationIndex() => new(
    [
        Organisation("O1", ["鼎盛資產管理股份有限公司"]),
        Organisation("O2", ["鼎盛資產管理有限公司台中分公司", "鼎盛資產管理有限公司"]),
        Organisation("O3", ["Dingsheng Asset Management Co., Ltd."]),
        Organisation("O4", ["宏遠投資股份有限公司"]),
        Organisation("O5", ["鼎盛"]),
        Organisation("O6", ["鼎盛華股份有限公司"]),
        Profile("P1", ["鼎盛資產管理有限公司"]),
        Organisation("V1", ["鼎盛資產管理有限公司"], "Vessel"),
    ]);

    private static readonly string[] Dingsheng = ["鼎盛資產管理股份有限公司", "Dingsheng Asset Management Ltd"];

    private static ScreenedSubject Subject(string partyType, params string[] names) =>
        new(SubjectRole.Customer, null, names, null, null, ["TW"], null, null, null, null, [], [], PartyType: partyType);

    private static IReadOnlyList<RetrievedCandidate> CaseSearch(ScreenedSubject s) =>
        ListSearch.Candidates(OrganisationIndex(), s, Aml.Core.IdentityAdjudication.DecisionOrder.IdentityDecisionPolicy.SearchDocuments(s));

    [Fact]
    public void A_legal_person_finds_organisation_records_by_stem_after_the_other_routes_and_never_a_person_or_vessel_record()
    {
        var hits = CaseSearch(Subject("法人", Dingsheng));

        Assert.Equal(
            [("DJ:O1", ProfileIndex.ExactAlias, "鼎盛資產管理股份有限公司"), ("DJ:O3", ProfileIndex.OrganisationStem, "Dingsheng Asset Management Co., Ltd."),
             ("DJ:O2", ProfileIndex.OrganisationStem, "鼎盛資產管理有限公司")],
            hits.Select(h => (h.ProfileKey.ToString(), h.Route, h.MatchedName)));
        Assert.All(hits, h => Assert.Equal((RetrievalMode.IndexSearch, false, 1.0), (h.Mode, h.Truncated, h.Score)));
    }

    [Fact]
    public void A_natural_person_beside_a_same_stem_organisation_gets_no_stem_candidate()
    {
        Assert.Equal(["DJ:O1"], CaseSearch(Subject("個人", Dingsheng)).Select(h => h.ProfileKey.ToString()));
        Assert.Equal(["DJ:O1"], OrganisationIndex().Candidates(Dingsheng, []).Select(h => h.ProfileKey.ToString()));
    }

    [Theory]
    [InlineData("鼎盛華有限公司")]
    [InlineData("鼎盛有限公司")]
    [InlineData("鼎盛○○管理股份有限公司")]
    public void A_short_stem_or_a_masked_name_finds_no_organisation(string name) =>
        Assert.Empty(OrganisationIndex().Candidates([name], [], organisations: true));

    [Theory]
    [InlineData(ProfileIndex.MaxCandidates + 1, true)]
    [InlineData(ProfileIndex.MaxCandidates, false)]
    public void The_stem_route_returns_at_most_max_candidates_and_the_snapshot_says_when_it_cut(int records, bool truncated)
    {
        var index = new ProfileIndex(Enumerable.Range(0, records).Select(i => Organisation($"{i:D3}", [$"鼎盛資產管理有限公司{i:D3}營業處"])));
        var hits = index.Candidates(["鼎盛資產管理股份有限公司"], [], organisations: true);

        Assert.Equal(Enumerable.Range(0, ProfileIndex.MaxCandidates).Select(i => $"DJ:{i:D3}"), hits.Select(h => h.ProfileKey.ToString()));
        Assert.All(hits, h => Assert.Equal((ProfileIndex.OrganisationStem, truncated), (h.Route, h.Truncated)));
        Assert.All(ListSearch.Read(ListSearch.Write(ListSearch.Of(1, hits))).Candidates, c => Assert.Equal(truncated, c.Truncated));
    }

    [Theory]
    [InlineData("Maria Jose Garcia Lopez", "Garcia Lopez, Maria Jose", ProfileIndex.ExactAlias)]
    [InlineData("WENHUACHANG", "Chang Wen-hua", ProfileIndex.ExactAlias)]
    [InlineData("朱志傑", "Chih-Chieh Chu", ProfileIndex.Reading)]
    [InlineData("Qu Quan Zhuan", "Chuan Chuan Chu", ProfileIndex.Reading)]
    [InlineData("SHAN HUOZHUO", "單和著", ProfileIndex.Reading)]
    public void A_name_the_comparison_accepts_is_a_candidate(string searched, string listed, string route)
    {
        var hit = Assert.Single(new ProfileIndex([Profile("1", [listed]), Profile("2", ["林美玲"])]).Candidates([searched], []));
        Assert.Equal(("DJ:1", route), (hit.ProfileKey.ToString(), hit.Route));
    }

    [Theory]
    [InlineData("張○華")]
    [InlineData("張?華")]
    public void A_masked_name_enters_neither_tier_on_either_side(string masked)
    {
        var index = new ProfileIndex([Profile("1", ["張文華"]), Profile("2", ["張華"]), Profile("3", [masked])]);
        Assert.Empty(index.Candidates([masked], []));
        Assert.DoesNotContain(index.Candidates(["張華"], []), h => h.ProfileKey.ToString() == "DJ:3");
        Assert.DoesNotContain(index.Search(masked), h => h.Route is ProfileIndex.ExactAlias or ProfileIndex.Reading);
    }

    [Theory]
    [InlineData("Chang Wen○", "Zhang Wen")]
    [InlineData("Zhang Wen", "Chang Wen○")]
    public void A_masked_latin_name_has_no_reading_match_on_either_side(string searched, string listed)
    {
        var index = new ProfileIndex([Profile("1", [listed])]);
        Assert.DoesNotContain(index.Search(searched), h => h.Route is ProfileIndex.ExactAlias or ProfileIndex.Reading);
        Assert.Empty(index.Candidates([searched], []));
    }

    [Theory]
    [InlineData("張Ó華")]
    [InlineData("陳Ô")]
    public void A_name_with_an_accented_mask_letter_beside_an_ideograph_is_exact_to_itself_and_a_candidate(string name)
    {
        Assert.Equal(ComparisonStatus.Exact, NameComparison.CompareNames([name], [name]).Status);
        Assert.NotEmpty(NameComparison.ExactKeys(name));
        var hit = Assert.Single(new ProfileIndex([Profile("1", [name])]).Candidates([name], []));
        Assert.Equal(("DJ:1", ProfileIndex.ExactAlias), (hit.ProfileKey.ToString(), hit.Route));
    }

    [Theory]
    [InlineData("LEE", "LI")]
    [InlineData("LEE WEN CHEN PAO", "CHEN BAO LI WEN")]
    public void A_shared_reading_the_comparison_rejects_is_no_candidate(string searched, string listed)
    {
        var (status, detail) = NameComparison.CompareNames([searched], [listed]);
        Assert.Equal(ComparisonStatus.Partial, status);
        Assert.NotEqual(Findings.RomanizationVariant, detail);
        Assert.Empty(new ProfileIndex([Profile("1", [listed])]).Candidates([searched], []));
    }

    [Fact]
    public void A_value_that_is_no_name_is_neither_indexed_nor_searched()
    {
        var index = new ProfileIndex([Profile("1", ["UNKNOWN"]), Profile("2", ["張文華"])]);
        Assert.Empty(index.Search("UNKNOWN"));
        Assert.Empty(index.Candidates(["UNKNOWN"], []));
    }

    [Fact]
    public void A_registration_number_finds_the_entity_holding_it()
    {
        var entity = Profile("9", ["福爾摩沙貿易有限公司"], null, docs: [new Document("REGISTRATION_NUMBER", "24536817", "TW")]);
        var hit = Assert.Single(new ProfileIndex([entity]).Candidates(["Formosa Trading Co."], [new Document("REGISTRATION_NUMBER", "24536817", "TW")]));
        Assert.Equal(("DJ:9", ProfileIndex.Document), (hit.ProfileKey.ToString(), hit.Route));
    }

    private static readonly Document Passport = new("PASSPORT", "P12345678", "TW");

    private static ProfileIndex DocumentIndex() => new(
    [
        Profile("P", ["Chang Wen-hua", "張文華"], docs: [Passport]),
        Profile("B", ["張文華"], docs: [Id]),
        Profile("A", ["Chang Wen-hua"], docs: [Id, new("PASSPORT", "-", "TW")]),
        Profile("S", ["張文成"], docs: [new("PASSPORT", "A12", "TW")]),
    ]);

    [Fact]
    public void A_document_finds_the_profile_holding_the_same_type_country_and_number()
    {
        var hit = Assert.Single(DocumentIndex().ByDocument(Passport));
        Assert.Equal(new RetrievedCandidate(new("P"), ProfileKey.Of("DJ:P"), "Chang Wen-hua", ProfileIndex.Document, 1, RetrievalMode.IndexSearch), hit);
    }

    [Fact]
    public void A_taiwan_id_without_issuing_country_finds_every_profile_holding_it_in_profile_key_order() =>
        Assert.Equal(["DJ:A", "DJ:B"], DocumentIndex().ByDocument(new("TW_NATIONAL_ID", "A123456789")).Select(h => h.ProfileKey.ToString()));

    [Theory]
    [InlineData("ARC", "P12345678", "TW")]
    [InlineData("PASSPORT", "P12345678", "US")]
    [InlineData("PASSPORT", "A12", "TW")]
    public void A_document_of_another_kind_or_without_a_comparable_number_finds_nothing(string type, string number, string? country) =>
        Assert.Empty(DocumentIndex().ByDocument(new Document(type, number, country)));

    [Fact]
    public void Each_profile_is_ranked_by_its_closest_alias()
    {
        var hits = new ProfileIndex([Profile("1", ["Lee Xu Zed Qa", "Lee Al Bo"]), Profile("2", ["Lee Mo"])]).Search("Lee Al Bo Cy");
        Assert.Equal([("DJ:1", "Lee Al Bo", ProfileIndex.Bm25), ("DJ:2", "Lee Mo", ProfileIndex.Bm25)], hits.Select(h => (h.ProfileKey.ToString(), h.MatchedName, h.Route)));
    }

    [Theory]
    [InlineData("Vandersmoulij", 12.0 / 26, true)]
    [InlineData("Vandermoulijx", 10.0 / 26, false)]
    public void A_latin_alias_on_the_ngram_floor_is_retrieved_and_one_below_is_not(string alias, double dice, bool retrieved)
    {
        Assert.Equal(dice, RetrievalMeasures.NGramScore("Vandersteenko", alias), 12);
        var hits = new ProfileIndex([Profile("1", [alias])]).Search("Vandersteenko");
        var expected = retrieved ? new[] { ("DJ:1", ProfileIndex.NGram) } : [];
        Assert.Equal(expected, hits.Select(h => (h.ProfileKey.ToString(), h.Route)));
    }

    [Theory]
    [InlineData("歐陽明星大海藍天水", 0.3, 2.0 / 61)]
    [InlineData("歐陽春星大海藍天水", 0.2, 1.0 / 61)]
    public void An_ngram_score_exactly_on_the_cjk_floor_counts_as_a_route(string alias, double dice, double fused)
    {
        Assert.Equal(dice, RetrievalMeasures.NGramScore("歐陽明月清風白雲山", alias));
        var hit = Assert.Single(new ProfileIndex([Profile("1", [alias])]).Search("歐陽明月清風白雲山"));
        Assert.Equal(fused, hit.Score);
    }

    [Fact]
    public void Top_k_returns_k_profiles_and_marks_truncation_only_beyond_k()
    {
        var index = new ProfileIndex([Profile("1", ["張文華"]), Profile("2", ["張文成"]), Profile("3", ["王文成"])]);
        var exactlyK = index.Search("張文強", top: 3);
        Assert.Equal(["DJ:2", "DJ:1", "DJ:3"], exactlyK.Select(h => h.ProfileKey.ToString()));
        Assert.All(exactlyK, h => Assert.False(h.Truncated));

        var cut = index.Search("張文強", top: 2);
        Assert.Equal(["DJ:2", "DJ:1"], cut.Select(h => h.ProfileKey.ToString()));
        Assert.All(cut, h => Assert.True(h.Truncated));
    }

    private static List<SourceProfile> LabelledIndexProfiles()
    {
        var list = new List<SourceProfile>
        {
            Profile("T01", ["張文華", "Chang Wen-Hua"]),
            Profile("T02", ["歐陽娜娜", "Ou-Yang Na-Na"]),
            Profile("T03", ["王瑋", "Wang Wei"]),
            Profile("T04", ["黃𥕢明"]),
            Profile("T05", ["Mohamed Alrashid"]),
            Profile("T06", ["Nguyễn Thị Hồng Nhung"]),
            Profile("T07", ["蔣經國", "Chiang Ching-kuo"]),
            Profile("T08", ["李明輝", "Lee Ming-Hui"]),
            Profile("T09", ["Chen Shui-bian"]),
        };
        string[] surnames = ["張", "王", "黃", "李", "林", "歐陽"];
        string[] given = ["文成", "文強", "明德", "偉", "娜", "建宏", "美玲", "明"];
        var n = 0;
        foreach (var s in surnames)
            foreach (var g in given)
                if (!list.Any(p => p.Names.Contains(s + g))) list.Add(Profile($"D{n++:D3}", [s + g]));
        foreach (var name in new[] { "Chang Wei-Hua", "Chang Wen-Cheng", "Wang Wei-Lin", "Lee Ming-Hsien", "Nguyen Van Hung",
                     "Nguyen Thi Lan", "Mohammed Hassan", "Mohammed Ali", "Mohammed Rashidi", "Chiang Wei-kuo" })
            list.Add(Profile($"D{n++:D3}", [name]));
        return list;
    }

    public static readonly TheoryData<string, string, string, int> Labelled = new()
    {
        { "romanization", "Zhang Wenhua", "DJ:T01", 1 },
        { "romanization", "Jhang Wun-Hua", "DJ:T01", 1 },
        { "romanization", "Jiang Jingguo", "DJ:T07", 1 },
        { "cross-script", "陳水扁", "DJ:T09", 4 },
        { "romanization", "Li Minghui", "DJ:T08", 1 },
        { "simplified", "张文华", "DJ:T01", 1 },
        { "simplified", "蒋经国", "DJ:T07", 1 },
        { "typo", "歐陽那娜", "DJ:T02", 1 },
        { "typo", "王偉", "DJ:T03", 2 },
        { "typo", "Mohammed Al-Rashid", "DJ:T05", 4 },
        { "reordered", "Wen-Hua Chang", "DJ:T01", 1 },
        { "reordered", "Na-Na Ou-Yang", "DJ:T02", 1 },
        { "diacritics", "Nguyen Thi Hong Nhung", "DJ:T06", 1 },
        { "rare character", "黃明", "DJ:T04", 3 },
        { "rare character", "黄𥕢明", "DJ:T04", 1 },
    };

    [Fact]
    public void Recall_at_10_on_the_labelled_variant_set_is_one_and_each_target_keeps_its_rank()
    {
        var index = new ProfileIndex(LabelledIndexProfiles());
        var (misses, ranked) = (new List<string>(), new List<string>());
        foreach (var row in Labelled)
        {
            var (kind, query, target, worstRank) = row.Data;
            var rank = index.Search(query, top: 10).Select(h => h.ProfileKey.ToString()).ToList().IndexOf(target) + 1;
            if (rank == 0) misses.Add($"{kind}: {query} → {target}");
            else if (rank > worstRank) ranked.Add($"{kind}: {query} → {target} at rank {rank}, expected {worstRank} or better");
        }
        foreach (var m in misses) TestContext.Current.TestOutputHelper?.WriteLine("miss " + m);
        Assert.Empty(misses);
        Assert.Empty(ranked);
    }

    [Fact]
    public void A_profile_key_given_twice_keeps_its_last_profile_only()
    {
        var index = new ProfileIndex([Profile("7", ["王建宏"]), Profile("7", ["李大華"])]);

        Assert.Empty(index.Search("王建宏"));
        var hit = Assert.Single(index.Search("李大華"));
        Assert.Equal(("DJ:7", "EXACT_ALIAS"), (hit.ProfileKey.ToString(), hit.Route));
    }
}
