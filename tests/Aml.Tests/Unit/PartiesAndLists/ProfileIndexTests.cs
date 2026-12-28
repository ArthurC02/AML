using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Normalization.NameForms;
using static Aml.Core.PartiesAndLists.Retrieval.ProfileIndex;
using static Aml.Tests.ProfileIndexInputs;

namespace Aml.Tests.Unit.PartiesAndLists;

[Unit(typeof(ProfileIndex))]
public class ProfileIndexTests
{
    [Fact]
    public void Search_rejects_a_negative_top_and_an_unbounded_one_returns_every_match()
    {
        var index = new ProfileIndex(SameSurnameCrowd());
        Assert.Throws<ArgumentOutOfRangeException>(() => index.Search("張文華", -1));
        Assert.Equal(index.Search("張文華", top: 100), index.Search("張文華", top: int.MaxValue));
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
        var hits = Index([.. others, "Mohamed Alrashid"]).Search("Mohammed Al-Rashid");
        Assert.Contains("DJ:11", hits.Keys());
        Assert.Equal(10, hits.Count);
        Assert.All(hits, h => Assert.True(h.Truncated));
    }

    [Fact]
    public void Exact_matches_are_never_cut_and_the_overflow_is_marked()
    {
        var index = Index([.. Enumerable.Repeat("張文華", 12), "張文成"]);
        var hits = index.Search("張文華", top: 10);
        Assert.Equal(12, hits.Count);
        Assert.All(hits, h => Assert.Equal((ExactAlias, true), (h.Route, h.Truncated)));

        var few = index.Search("張文成", top: 20);
        Assert.Equal("DJ:13", few.Keys().First());
        Assert.All(few, h => Assert.False(h.Truncated));
    }

    [Fact]
    public void The_reading_tier_is_never_cut_by_top()
    {
        string[] homophones = ["Chang Wen-hua", "張文樺", "張聞華", "章文華", "漳文華"];
        var index = Index([.. homophones, "張文成"]);

        var cut = index.Search("張文華", top: 2);
        Assert.Equal(homophones.Order(StringComparer.Ordinal), cut.Select(h => h.MatchedName));
        Assert.All(cut, h => Assert.Equal((Reading, true), (h.Route, h.Truncated)));

        var all = index.Search("張文華", top: 10);
        Assert.Equal((6, ("DJ:6", Bm25)), (all.Count, all.Routes().Last()));
        Assert.All(all, h => Assert.False(h.Truncated));
    }

    [Fact]
    public void An_empty_query_key_or_a_value_that_is_no_name_is_neither_indexed_nor_searched()
    {
        var index = new ProfileIndex([Keyed("1", "-", "張文華"), Keyed("2", "—"), Keyed("3", "UNKNOWN")]);
        Assert.All(["---", "  ", "UNKNOWN"], none => Assert.Empty(index.Search(none)));
        Assert.Empty(index.Candidates(["UNKNOWN"], []));
        Assert.DoesNotContain(index.Search("張文成"), h => h.MatchedName is "-" or "—");
    }

    [Theory]
    [InlineData("王偉", "王瑋")]
    [InlineData("黃明", "黃𥕢明")]
    public void One_differing_character_in_a_short_chinese_name_still_reaches_the_ngram_floor(string query, string alias)
    {
        Assert.True(RetrievalMeasures.NGramScore(query, alias) >= NGramFloorCjk);
        Assert.Equal(["DJ:1"], Index(alias, "林美玲").Search(query).Keys());
    }

    [Theory]
    [InlineData("Vandersmoulij", 12.0 / 26, true)]
    [InlineData("Vandermoulijx", 10.0 / 26, false)]
    public void A_latin_alias_on_the_ngram_floor_is_retrieved_and_one_below_is_not(string alias, double dice, bool retrieved)
    {
        Assert.Equal(dice, RetrievalMeasures.NGramScore("Vandersteenko", alias), 12);
        Assert.Equal(retrieved ? [("DJ:1", NGram)] : [], Index(alias).Search("Vandersteenko").Routes());
    }

    [Theory]
    [InlineData("歐陽明星大海藍天水", 0.3, 2.0 / 61)]
    [InlineData("歐陽春星大海藍天水", 0.2, 1.0 / 61)]
    public void An_ngram_score_exactly_on_the_cjk_floor_counts_as_a_route(string alias, double dice, double fused)
    {
        Assert.Equal(dice, RetrievalMeasures.NGramScore("歐陽明月清風白雲山", alias));
        Assert.Equal(fused, Assert.Single(Index(alias).Search("歐陽明月清風白雲山")).Score);
    }

    [Fact]
    public void A_profile_reached_by_reading_key_ranks_between_the_exact_tier_and_the_fused_rest()
    {
        var hits = Index("張文華", "張文民", "Chang Wen-Hua").Search("張文華");
        Assert.Equal([("DJ:1", ExactAlias), ("DJ:3", Reading), ("DJ:2", Bm25)], hits.Routes());
        Assert.Equal([1.0, 1.0, 2.0 / 61], hits.Select(h => h.Score));
    }

    [Theory]
    [InlineData("張文華", "Chang Wen-hua")]
    [InlineData("Chang Wen-hua", "張文華")]
    [InlineData("Zhang Wenhua", "Chang Wen-hua")]
    public void A_whole_name_reading_match_comes_before_every_same_surname_name_however_crowded(string query, string listName)
    {
        var hits = new ProfileIndex(SameSurnameCrowd().Append(Keyed("T", listName))).Search(query, top: 3);
        Assert.Equal((3, ("DJ:T", Reading, listName), 1.0), (hits.Count, hits.Named().First(), hits[0].Score));
        Assert.All(hits.Skip(1), h => Assert.Contains(h.Route, new[] { Bm25, NGram }));
        Assert.All(hits, h => Assert.True(h.Truncated));
    }

    [Fact]
    public void A_profile_with_an_exact_and_a_reading_alias_appears_once_as_exact() =>
        Assert.Equal([("DJ:1", ExactAlias, "張文華")], new ProfileIndex([Keyed("1", "張文華", "Chang Wen-hua")]).Search("張文華").Named());

    [Fact]
    public void Several_name_forms_search_as_one_with_each_profile_once()
    {
        var index = new ProfileIndex([Keyed("A", "David Chang"), Keyed("B", "Chang Wen-hua"), Keyed("C", "張文華", "David Chang"), Keyed("D", "Chang Wen-hua", "David Chang")]);
        Assert.Equal(
            [("DJ:A", ExactAlias, "David Chang"), ("DJ:C", ExactAlias, "David Chang"), ("DJ:D", ExactAlias, "David Chang"), ("DJ:B", Reading, "Chang Wen-hua")],
            index.Search(["張文華", "DAVID CHANG"]).Named());
    }

    [Fact]
    public void Blank_name_forms_are_ignored_and_one_name_searches_as_the_single_name_overload()
    {
        var index = new ProfileIndex(SameSurnameCrowd().Append(Keyed("T", "Chang Wen-hua")));
        Assert.Empty(index.Search(["", "  ", "---"]));
        Assert.Equal(index.Search("張文華", 5), index.Search(["", "張文華"], 5));
    }

    [Fact]
    public void A_name_without_reading_keys_still_returns_its_exact_and_fused_results()
    {
        const string unread = "張華";
        Assert.Empty(Romanization.ReadingKeys(unread));
        Assert.Equal([("DJ:1", ExactAlias), ("DJ:2", Bm25)], Index(unread, "張明").Search(unread).Routes());
    }

    [Fact]
    public void Each_profile_is_ranked_by_its_closest_alias() =>
        Assert.Equal([("DJ:1", Bm25, "Lee Al Bo"), ("DJ:2", Bm25, "Lee Mo")],
            new ProfileIndex([Keyed("1", "Lee Xu Zed Qa", "Lee Al Bo"), Keyed("2", "Lee Mo")]).Search("Lee Al Bo Cy").Named());

    [Theory]
    [InlineData(3, "DJ:2,DJ:1,DJ:3", false)]
    [InlineData(2, "DJ:2,DJ:1", true)]
    public void Top_k_returns_k_profiles_and_marks_truncation_only_beyond_k(int top, string keys, bool truncated)
    {
        var hits = Index("張文華", "張文成", "王文成").Search("張文強", top: top);
        Assert.Equal(keys.Split(','), hits.Keys());
        Assert.All(hits, h => Assert.Equal(truncated, h.Truncated));
    }

    [Fact]
    public void A_profile_key_given_twice_keeps_its_last_profile_only()
    {
        var index = new ProfileIndex([Keyed("7", "王建宏"), Keyed("7", "李大華")]);
        Assert.Empty(index.Search("王建宏"));
        Assert.Equal([("DJ:7", "EXACT_ALIAS")], index.Search("李大華").Routes());
    }
}
