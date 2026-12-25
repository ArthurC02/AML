using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.NameForms;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(NameComparison), typeof(Romanization))]
public class NameComparisonTests
{
    private static (ComparisonStatus Status, string? Detail) Compare(string subject, string profile) =>
        NameComparison.CompareNames([subject], [profile]);

    [Theory]
    [InlineData("黃𥕢明", "黃明")]
    [InlineData("陳𡔙明", "陳𠀀明")]
    [InlineData("陳明", "陳明")]
    public void Rare_characters_are_kept_per_code_point(string subject, string profile) =>
        Assert.NotEqual(Exact, Compare(subject, profile).Status);

    [Theory]
    [InlineData("黃?明")]
    [InlineData("黃＊明")]
    [InlineData("黃�明")]
    public void Unknown_characters_are_never_exact(string name)
    {
        Assert.NotEqual(Exact, Compare(name, name).Status);
        Assert.NotEqual(Exact, Compare(name, "黃明").Status);
    }

    [Fact]
    public void Name_key_keeps_supplementary_characters_and_marks_unknown_ones()
    {
        Assert.Equal("黃𥕢明", NameComparison.NameKey("黃𥕢明"));
        Assert.Equal("黃?明", NameComparison.NameKey("黃＊明"));
    }

    [Theory]
    [InlineData("張華", "張○華", Partial)]
    [InlineData("張華", "張〇華", Partial)]
    [InlineData("張○華", "張○○華", Partial)]
    [InlineData("張○華", "張○華", Partial)]
    [InlineData("張Ｏ華", "張O華", Partial)]
    [InlineData("張X華", "張x華", Partial)]
    [InlineData("張XX華", "張XX華", Partial)]
    [InlineData("UNKNOWN", "UNKNOWN", SubjectMissing)]
    [InlineData("張文華", "A123456789", ProfileMissing)]
    [InlineData("張o華", "張ｏ華", Partial)]
    [InlineData("林OO", "林ＯＯ", Partial)]
    [InlineData("張文華X", "張文華X", Partial)]
    [InlineData("X文華", "X文華", Partial)]
    [InlineData("XX文華", "XX文華", Partial)]
    [InlineData("黃𥕢X", "黃𥕢X", Partial)]
    [InlineData("張文華Xα", "張文華Xα", Partial)]
    [InlineData("Oscar Xu", "OSCAR XU", Exact)]
    [InlineData("AB12", "AB12", Exact)]
    [InlineData("張張張", "張張張", Exact)]
    [InlineData("王大明Oscar", "王大明Oscar", Exact)]
    [InlineData("張文華Xu", "張文華Xu", Exact)]
    [InlineData("Max王大明", "Max王大明", Exact)]
    [InlineData("張文華XḀ", "張文華XḀ", Exact)]
    [InlineData("張文華Xỿ", "張文華Xỿ", Exact)]
    [InlineData("王😀X", "王😀X", Exact)]
    public void A_masked_name_is_never_exact_and_a_value_that_is_not_a_name_is_missing(string subject, string profile, ComparisonStatus status) =>
        Assert.Equal(status, Compare(subject, profile).Status);

    [Theory]
    [InlineData("張文華", true)]
    [InlineData("Chang Wen-hua", true)]
    [InlineData("張○華", true)]
    [InlineData("", false)]
    [InlineData("-", false)]
    [InlineData("N/A", false)]
    [InlineData("無", false)]
    [InlineData("UNKNOWN", false)]
    [InlineData("NULL", false)]
    [InlineData("1980/05/20", false)]
    [InlineData("A123456789", false)]
    [InlineData("AB-123456", false)]
    [InlineData("A-12345", true)]
    [InlineData("ABC123456", true)]
    [InlineData("Chang1Wen2Hua2", true)]
    [InlineData("Hans Null", true)]
    [InlineData("Na", false)]
    [InlineData("None", false)]
    [InlineData("S1234567A", false)]
    [InlineData("A123456(A)", false)]
    [InlineData("A1234567(0)", false)]
    [InlineData("A123456AB", true)]
    public void Is_name_is_the_one_validity_check_of_a_name(string value, bool isName) =>
        Assert.Equal(isName, NameComparison.IsName(value));

    [Fact]
    public void Masks_are_read_only_by_the_equality_test() =>
        Assert.Equal(("張華", "張O華"), (NameComparison.NameKey("張○華"), NameComparison.NameKey("張O華")));

    [Theory]
    [InlineData("Nguyễn Văn Hùng", "Nguyễn Văn Hưng")]
    [InlineData("José", "Jose")]
    public void Match_only_after_diacritic_folding_is_disclosed(string subject, string profile)
    {
        Assert.Equal((Exact, NameComparison.DiacriticVariant), Compare(subject, profile));
        Assert.Equal((Exact, (string?)null), Compare(subject, subject));
    }

    [Theory]
    [InlineData("ゴウダ", "コウダ", Partial, null)]
    [InlineData("パク", "ハク", Partial, null)]
    [InlineData("みすゞ", "みすゝ", Partial, null)]
    [InlineData("ミスヾ", "ミスヽ", Partial, null)]
    [InlineData("ゴウダ", "ゴウダ", Exact, null)]
    [InlineData("ゴウダ", "ゴウダ", Exact, null)]
    [InlineData("ゴウダ Nguyễn", "ゴウダ Nguyen", Exact, NameComparison.DiacriticVariant)]
    public void Kana_voicing_marks_are_not_accents(string subject, string profile, ComparisonStatus status, string? detail)
    {
        var r = Compare(subject, profile);
        Assert.Equal(status, r.Status);
        if (status == Exact) Assert.Equal(detail, r.Detail);
        Assert.Equal(status == Exact, NameComparison.ExactKeys(subject).Intersect(NameComparison.ExactKeys(profile)).Any());
    }

    [Theory]
    [InlineData("Alexͅ Vale", "AlexΙ Vale", Partial)]
    [InlineData("Alexͅ Vale", "Alex Vale", Exact)]
    public void A_mark_never_equals_a_letter(string subject, string profile, ComparisonStatus status)
    {
        Assert.Equal(status, Compare(subject, profile).Status);
        Assert.Equal(status == Exact, NameComparison.ExactKeys(subject).Intersect(NameComparison.ExactKeys(profile)).Any());
    }

    [Fact]
    public void A_folded_key_keeps_the_voiced_kana_composed() =>
        Assert.Equal(("ゴウダ", "パク"), (NameComparison.NameKey("ゴウダ"), NameComparison.NameKey("パク")));

    [Theory]
    [InlineData("Đặng Văn Đức", "Dang Van Duc")]
    [InlineData("đặng văn đức", "DANG VAN DUC")]
    public void Vietnamese_d_with_stroke_folds_to_d_in_comparison_and_retrieval_keys(string subject, string profile)
    {
        Assert.Equal((Exact, NameComparison.DiacriticVariant), Compare(subject, profile));
        Assert.Equal("DANGVANDUC", NameComparison.NameKey(subject));
        Assert.Contains("DUCDANGVAN", NameComparison.NameKeys(subject));
    }

    [Fact]
    public void Names_without_letters_are_never_exact() =>
        Assert.Equal((Partial, NameComparison.NotComparableCrossScript), Compare("、", "·"));

    [Theory]
    [InlineData("WEN-HUA　CHANG", "CHANG WEN-HUA")]
    [InlineData("穆罕默德·阿里", "阿里·穆罕默德")]
    [InlineData("Ming Chen", "Chen Ming")]
    public void Match_only_after_reordering_is_disclosed(string subject, string profile) =>
        Assert.Equal((Exact, NameComparison.NameOrderVariant), Compare(subject, profile));

    [Fact]
    public void Source_order_match_has_no_order_finding()
    {
        Assert.Equal((Exact, (string?)null), Compare("Chen Ming", "CHEN  MING"));
        Assert.Equal((Exact, $"{Findings.VariantCharacters}；{NameComparison.NameOrderVariant}"), Compare("文華 张", "張 文華"));
    }

    [Theory]
    [InlineData("Zhang Wenhua", "Chang Wen-Hua")]
    [InlineData("Ouyang Xiu", "Ou-Yang Hsiu")]
    [InlineData("Hsueh Liou", "Syue Liu")]
    [InlineData("JHONG JENN SHENG", "Ren Sheng Zhong")]
    public void Romanization_segments_syllables_across_systems(string subject, string profile) =>
        Assert.Equal((Partial, Findings.RomanizationVariant), Compare(subject, profile));

    [Fact]
    public void Different_taiwanese_syllables_are_not_a_romanization_variant() =>
        Assert.NotEqual(Findings.RomanizationVariant, Compare("Chang Chih-Hung", "Chang Chi-Hung").Detail);

    [Fact]
    public void Opencc_one_to_one_characters_fold()
    {
        Assert.Equal((Exact, Findings.VariantCharacters), Compare("蒋经国", "蔣經國"));
        Assert.Equal(Partial, Compare("后志明", "後志明").Status);
        Assert.Equal(Partial, Compare("余志明", "餘志明").Status);
        Assert.Equal(Partial, Compare("涂志明", "塗志明").Status);
    }

    [Theory]
    [InlineData("傑", "杰")]
    [InlineData("啟", "啓")]
    [InlineData("啟", "启")]
    [InlineData("啓", "启")]
    [InlineData("眾", "衆")]
    [InlineData("眾", "众")]
    [InlineData("衆", "众")]
    [InlineData("涂", "凃")]
    [InlineData("真", "眞")]
    [InlineData("衛", "衞")]
    [InlineData("青", "靑")]
    [InlineData("清", "淸")]
    [InlineData("為", "爲")]
    [InlineData("高", "髙")]
    [InlineData("寶", "寳")]
    [InlineData("柏", "栢")]
    [InlineData("妍", "姸")]
    [InlineData("嫻", "嫺")]
    [InlineData("敘", "敍")]
    [InlineData("珍", "珎")]
    [InlineData("裏", "裡")]
    [InlineData("麵", "麪")]
    [InlineData("匯", "滙")]
    [InlineData("產", "産")]
    [InlineData("教", "敎")]
    [InlineData("線", "綫")]
    [InlineData("妙", "玅")]
    [InlineData("柳", "栁")]
    [InlineData("勳", "勛")]
    [InlineData("坤", "堃")]
    [InlineData("广", "廣")]
    [InlineData("万", "萬")]
    [InlineData("党", "黨")]
    [InlineData("须", "須")]
    [InlineData("为", "為")]
    [InlineData("麺", "麵")]
    public void Controlled_variant_pairs_fold_both_ways(string a, string b)
    {
        Assert.Equal((Exact, Findings.VariantCharacters), Compare($"林{a}明", $"林{b}明"));
        Assert.Equal((Exact, Findings.VariantCharacters), Compare($"林{b}明", $"林{a}明"));
    }

    [Theory]
    [InlineData("哲", "喆")]
    [InlineData("梁", "樑")]
    [InlineData("凌", "淩")]
    [InlineData("岡", "崗")]
    [InlineData("著", "着")]
    [InlineData("妝", "粧")]
    [InlineData("凃", "塗")]
    public void Characters_kept_apart_do_not_fold(string a, string b) =>
        Assert.Equal(Partial, Compare($"林{a}明", $"林{b}明").Status);

    [Fact]
    public void Cross_script_names_are_not_compared()
    {
        Assert.Equal((Partial, NameComparison.NotComparableCrossScript), Compare("張文華", "CHANG Wen-Hua"));
        Assert.StartsWith("NOT_IDENTICAL_AFTER_NORMALIZATION", NameComparison.CompareNames(["張文華", "CHANG Wen-Hua"], ["張文樺"]).Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("MARTHA", "MARHTA", 0.961)]
    [InlineData("DWAYNE", "DUANE", 0.840)]
    [InlineData("DIXON", "DICKSONX", 0.813)]
    [InlineData("HANNAH", "HANAHN", 0.942)]
    [InlineData("ABCDEFGH", "ABXYZWVU", 0.5)]
    [InlineData("ABC", "ABC", 1.0)]
    [InlineData("ABC", "XYZ", 0.0)]
    [InlineData("", "ABC", 0.0)]
    public void Jaro_winkler_known_values(string a, string b, double expected) =>
        Assert.Equal(expected, Similarity.JaroWinkler(a, b), 3);

    [Fact]
    public void Reading_keys_meet_across_scripts()
    {
        var han = Romanization.ReadingKeys("陳水扁");
        Assert.Contains("CHENSHUIBIAN", han);
        Assert.Contains("CHENSHUIBIAN", Romanization.ReadingKeys("Chen Shui-bian"));
        Assert.NotEmpty(han.Intersect(Romanization.ReadingKeys("Shui-bian Chen")));
        Assert.Contains("ZENGGUOFAN", Romanization.ReadingKeys("曾國藩"));
        Assert.InRange(Romanization.ReadingKeys("單單單單單").Count, 1, Romanization.MaxReadingKeys);
        Assert.Empty(Romanization.ReadingKeys("黃?明"));
        Assert.Empty(Romanization.ReadingKeys("Smith-Jones"));
    }

    [Theory]
    [InlineData("王○○", "王○○")]
    [InlineData("王ＯＯ", "王○○")]
    [InlineData("王OO", "王○○")]
    [InlineData("王〇明", "王○明")]
    [InlineData("王大明", "王大明")]
    [InlineData("JOHN O", "JOHN O")]
    [InlineData("○○", "○○")]
    [InlineData("王O明A", "王O明A")]
    public void A_masked_name_writes_every_masking_character_as_one(string name, string expected) =>
        Assert.Equal(expected, CjkText.MaskedForm(name));

    [Theory]
    [InlineData("那哪咯")]
    [InlineData("那哪呵欸")]
    public void A_chinese_name_keeps_at_most_64_reading_keys(string name)
    {
        var read = Romanization.ReadingKeys(name);
        Assert.Equal((64, 64), (read.Count, read.Distinct().Count()));
    }

    [Fact]
    public void Full_width_latin_letters_and_the_surname_variant_fold()
    {
        Assert.Equal(Exact, Compare("ＷＡＮＧ ＭＩＮＧ", "Wang Ming").Status);
        Assert.Equal((Exact, Findings.VariantCharacters), Compare("鍾仁聲", "鐘仁聲"));
        Assert.Equal((Exact, (string?)null), Compare("鐘仁聲", "鐘仁聲"));
        Assert.Equal(Partial, Compare("鍾仁聲", "鐘任聲").Status);
    }

    [Fact]
    public void Romanization_needs_every_syllable_and_never_reaches_chinese()
    {
        Assert.NotEqual(Findings.RomanizationVariant, NameComparison.CompareNames(["CHUNG JEN"], ["Zhong Ren Sheng"]).Detail);
        Assert.NotEqual(Findings.RomanizationVariant, NameComparison.CompareNames(["CHUNG JEN SHENG"], ["Zhong Lin Sheng"]).Detail);
        Assert.NotEqual(Findings.RomanizationVariant, NameComparison.CompareNames(["CHUNG JEN SHENG"], ["鍾仁聲"]).Detail);
    }

    [Fact]
    public void Name_similarity_is_disclosed_on_partial_only()
    {
        var (status, detail) = NameComparison.CompareNames(["張文華"], ["張文樺"]);
        Assert.Equal(Partial, status);
        Assert.Equal("NOT_IDENTICAL_AFTER_NORMALIZATION（Jaro-Winkler 0.82，Levenshtein 1，DISSIMILAR）", detail);
    }

    [Fact]
    public void Name_similarity_exactly_at_the_threshold_is_similar()
    {
        Assert.Equal(NameComparison.NameSimilarityThresholdLatin, Similarity.JaroWinkler("KARINA", "KORINA"));
        Assert.Equal((Partial, "NOT_IDENTICAL_AFTER_NORMALIZATION（Jaro-Winkler 0.90，Levenshtein 1，SIMILAR）"),
            NameComparison.CompareNames(["KARINA"], ["KORINA"]));
    }
}
