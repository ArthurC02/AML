using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.NameForms;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(NameComparison))]
public class NameComparisonTests
{
    private const string BothFindings = Findings.VariantCharacters + "；" + NameComparison.NameOrderVariant;

    private static (ComparisonStatus Status, string? Detail) Compare(string subject, string profile) => NameComparison.CompareNames([subject], [profile]);

    [Theory]
    [InlineData("黃𥕢明", "黃明")]
    [InlineData("陳𡔙明", "陳𠀀明")]
    [InlineData("陳明", "陳明")]
    [InlineData("黃?明", "黃?明")]
    [InlineData("黃?明", "黃明")]
    [InlineData("黃＊明", "黃＊明")]
    [InlineData("黃＊明", "黃明")]
    [InlineData("黃�明", "黃�明")]
    [InlineData("黃�明", "黃明")]
    public void A_rare_character_is_kept_and_an_unknown_one_is_never_exact(string subject, string profile) => Assert.NotEqual(Exact, Compare(subject, profile).Status);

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
    [InlineData("臺北一〇一投資", Partial)]
    [InlineData("張Ó華", Exact)]
    [InlineData("陳Ô", Exact)]
    public void An_accented_letter_is_no_mask_and_has_an_exact_key_and_the_ideographic_zero_is_one(string name, ComparisonStatus status) =>
        Assert.Equal((status, status == Exact), (Compare(name, name).Status, NameComparison.ExactKeys(name).Any()));

    [Theory]
    [InlineData("張文華|Chang Wen-hua|張○華|A-12345|ABC123456|Chang1Wen2Hua2|Hans Null|A123456AB", true)]
    [InlineData("|-|N/A|無|UNKNOWN|NULL|1980/05/20|A123456789|AB-123456|Na|None|S1234567A|A123456(A)|A1234567(0)", false)]
    public void Is_name_is_the_one_validity_check_of_a_name(string values, bool isName) => Assert.All(values.Split('|'), value => Assert.Equal(isName, NameComparison.IsName(value)));

    [Theory]
    [InlineData("黃𥕢明", "黃𥕢明")]
    [InlineData("黃＊明", "黃?明")]
    [InlineData("張○華", "張華")]
    [InlineData("張O華", "張O華")]
    [InlineData("Đặng Văn Đức", "DANGVANDUC")]
    [InlineData("đặng văn đức", "DANGVANDUC")]
    [InlineData("ゴウダ", "ゴウダ")]
    [InlineData("パク", "パク")]
    public void The_name_key_folds_accents_and_keeps_rare_masked_and_voiced_characters_apart(string name, string key) => Assert.Equal(key, NameComparison.NameKey(name));

    [Theory]
    [InlineData("Nguyễn Văn Hùng", "Nguyễn Văn Hưng", NameComparison.DiacriticVariant)]
    [InlineData("José", "Jose", NameComparison.DiacriticVariant)]
    [InlineData("Đặng Văn Đức", "Dang Van Duc", NameComparison.DiacriticVariant)]
    [InlineData("đặng văn đức", "DANG VAN DUC", NameComparison.DiacriticVariant)]
    [InlineData("ゴウダ Nguyễn", "ゴウダ Nguyen", NameComparison.DiacriticVariant)]
    [InlineData("Nguyễn Văn Hùng", "Nguyễn Văn Hùng", null)]
    [InlineData("José", "José", null)]
    [InlineData("ゴウダ", "ゴウダ", null)]
    [InlineData("WEN-HUA　CHANG", "CHANG WEN-HUA", NameComparison.NameOrderVariant)]
    [InlineData("穆罕默德·阿里", "阿里·穆罕默德", NameComparison.NameOrderVariant)]
    [InlineData("Ming Chen", "Chen Ming", NameComparison.NameOrderVariant)]
    [InlineData("Chen Ming", "CHEN  MING", null)]
    [InlineData("ＷＡＮＧ ＭＩＮＧ", "Wang Ming", null)]
    [InlineData("文華 张", "張 文華", BothFindings)]
    [InlineData("蒋经国", "蔣經國", Findings.VariantCharacters)]
    [InlineData("鍾仁聲", "鐘仁聲", Findings.VariantCharacters)]
    [InlineData("鐘仁聲", "鐘仁聲", null)]
    public void A_match_only_after_folding_or_reordering_is_exact_and_disclosed(string subject, string profile, string? finding) =>
        Assert.Equal((Exact, finding), Compare(subject, profile));

    [Theory]
    [InlineData("ゴウダ", "コウダ", Partial)]
    [InlineData("パク", "ハク", Partial)]
    [InlineData("みすゞ", "みすゝ", Partial)]
    [InlineData("ミスヾ", "ミスヽ", Partial)]
    [InlineData("ゴウダ", "ゴウダ", Exact)]
    [InlineData("ゴウダ", "ゴウダ", Exact)]
    [InlineData("ｺﾞｳﾀﾞ", "ゴウダ", Exact)]
    [InlineData("Alexͅ Vale", "AlexΙ Vale", Partial)]
    [InlineData("Alexͅ Vale", "Alex Vale", Exact)]
    public void A_voicing_mark_is_no_accent_and_a_mark_never_equals_a_letter(string subject, string profile, ComparisonStatus status)
    {
        Assert.Equal(status, Compare(subject, profile).Status);
        Assert.Equal(status == Exact, NameComparison.ExactKeys(subject).Intersect(NameComparison.ExactKeys(profile)).Any());
    }

    [Theory]
    [InlineData("傑杰 啟啓 啟启 啓启 眾衆 眾众 衆众 涂凃 真眞 衛衞 青靑 清淸 為爲 高髙 寶寳 柏栢 妍姸 嫻嫺 敘敍 珍珎 裏裡 麵麪 匯滙 產産 教敎 線綫 妙玅 柳栁 勳勛 坤堃 广廣 万萬 党黨 须須 为為 麺麵", true)]
    [InlineData("哲喆 梁樑 凌淩 岡崗 著着 妝粧 凃塗 后後 余餘 涂塗", false)]
    public void Only_controlled_variant_pairs_fold_and_both_ways(string pairs, bool folds) => Assert.All(pairs.Split(' '), pair =>
    {
        var (one, other) = ($"林{pair[0]}明", $"林{pair[1]}明");
        Assert.Equal((folds ? Exact : Partial, folds), (Compare(one, other).Status, Compare(one, other).Detail == Findings.VariantCharacters));
        Assert.Equal((folds ? Exact : Partial, folds), (Compare(other, one).Status, Compare(other, one).Detail == Findings.VariantCharacters));
    });

    [Theory]
    [InlineData("后志明", "後志明")]
    [InlineData("余志明", "餘志明")]
    [InlineData("涂志明", "塗志明")]
    public void Surnames_that_look_alike_are_never_folded(string one, string other) => Assert.Equal(Partial, Compare(one, other).Status);

    [Fact]
    public void Voiced_kana_agree_composed_and_decomposed_and_beside_a_folded_accent()
    {
        var (composed, decomposed) = (CodePoints.Chars("{30B4}{30A6}{30C0}"), CodePoints.Chars("{30B3}{3099}{30A6}{30C0}"));
        Assert.All([composed, decomposed], other => Assert.Equal((Exact, null), Compare(composed, other)));
        Assert.Equal(composed, NameComparison.NameKey(decomposed));
        Assert.NotEmpty(NameComparison.ExactKeys(composed + " Nguyễn").Intersect(NameComparison.ExactKeys(composed + " Nguyen")));
    }

    [Theory]
    [InlineData("Zhang Wenhua", "Chang Wen-Hua", true)]
    [InlineData("Ouyang Xiu", "Ou-Yang Hsiu", true)]
    [InlineData("Hsueh Liou", "Syue Liu", true)]
    [InlineData("JHONG JENN SHENG", "Ren Sheng Zhong", true)]
    [InlineData("Chang Chih-Hung", "Chang Chi-Hung", false)]
    [InlineData("CHUNG JEN", "Zhong Ren Sheng", false)]
    [InlineData("CHUNG JEN SHENG", "Zhong Lin Sheng", false)]
    [InlineData("CHUNG JEN SHENG", "鍾仁聲", false)]
    public void Romanization_agrees_across_systems_only_with_every_syllable(string subject, string profile, bool variant)
    {
        Assert.Equal((Partial, variant), (Compare(subject, profile).Status, Compare(subject, profile).Detail == Findings.RomanizationVariant));
    }

    [Theory]
    [InlineData("張文華", "CHANG Wen-Hua", EvidenceDetails.NotComparableCrossScript)]
    [InlineData("、", "·", EvidenceDetails.NotComparableCrossScript)]
    [InlineData("張文華", "張文樺", "NOT_IDENTICAL_AFTER_NORMALIZATION（Jaro-Winkler 0.82，Levenshtein 1，DISSIMILAR）")]
    [InlineData("KARINA", "KORINA", "NOT_IDENTICAL_AFTER_NORMALIZATION（Jaro-Winkler 0.90，Levenshtein 1，SIMILAR）")]
    public void A_partial_name_discloses_its_similarity_or_that_the_scripts_differ(string subject, string profile, string detail) =>
        Assert.Equal((Partial, detail), Compare(subject, profile));

    [Fact]
    public void The_similarity_threshold_itself_is_similar_and_a_name_in_the_same_script_is_compared()
    {
        Assert.Equal(NameComparison.NameSimilarityThreshold, Similarity.JaroWinkler("KARINA", "KORINA"));
        Assert.StartsWith("NOT_IDENTICAL_AFTER_NORMALIZATION", NameComparison.CompareNames(["張文華", "CHANG Wen-Hua"], ["張文樺"]).Detail, StringComparison.Ordinal);
        Assert.Equal(Partial, Compare("鍾仁聲", "鐘任聲").Status);
        Assert.Contains("DUCDANGVAN", NameComparison.NameKeys("Đặng Văn Đức"));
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
    public void A_masked_name_writes_every_masking_character_as_one(string name, string expected) => Assert.Equal(expected, CjkText.MaskedForm(name));
}
