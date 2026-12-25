using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.NameForms;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Unit.SharedKernel;

/// <summary>Name keys, comparison relaxations, romanization, variant folding, similarity and reading keys.</summary>
[Unit(typeof(NameComparison), typeof(Romanization))]
public class NameComparisonTests
{
    private static (ComparisonStatus Status, string? Detail) Compare(string subject, string profile) =>
        NameComparison.CompareNames([subject], [profile]);

    // NameKey skips normalization for names made only of ASCII and CJK Unified Ideographs; that holds only if no such
    // character changes under NFKC or NFD, and none composes with another, since none is a combining mark.
    [Fact]
    public void Ascii_and_cjk_unified_ideographs_are_unchanged_by_every_normalization_the_key_uses()
    {
        var invariant = Enumerable.Range(0, 0x80).Concat(Enumerable.Range(0x4E00, 0x9FFF - 0x4E00 + 1)).Select(c => ((char)c).ToString()).ToList();
        Assert.All(invariant, s => Assert.Equal((s, s), (s.Normalize(System.Text.NormalizationForm.FormKC), s.Normalize(System.Text.NormalizationForm.FormD))));
        Assert.DoesNotContain(invariant, s => char.GetUnicodeCategory(s[0]) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark);
        Assert.Equal("張文華WANG", NameComparison.NameKey("張文華 Wang"));
    }

    // Name words split on char.IsWhiteSpace, which must agree with a regex \s split on every UTF-16 code unit.
    [Fact]
    public void Name_words_split_on_the_same_white_space_as_regex()
    {
        var whiteSpace = new System.Text.RegularExpressions.Regex("^\\s$");
        Assert.All(Enumerable.Range(0, 0x10000), c => Assert.Equal(whiteSpace.IsMatch(((char)c).ToString()), char.IsWhiteSpace((char)c)));
    }

    [Theory]                                // supplementary-plane and private-use characters stay in the key
    [InlineData("黃𥕢明", "黃明")]
    [InlineData("陳𡔙明", "陳𠀀明")]
    [InlineData("陳明", "陳明")]
    public void Rare_characters_are_kept_per_code_point(string subject, string profile) =>
        Assert.NotEqual(Exact, Compare(subject, profile).Status);

    [Theory]                                // an unknown character is never EXACT, not even against itself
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

    // A name holding a mask (○ ◯ ● ＊ * ? ？ × U+FFFD, or O X x standing between two CJK characters) holds an unknown
    // character: never EXACT, so never a name prerequisite. A value that is not a name
    // (a placeholder, digits only, a document number's form) is missing on its side.
    [Theory]
    [InlineData("張華", "張○華", Partial)]
    [InlineData("張華", "張◯華", Partial)]
    [InlineData("張華", "張●華", Partial)]
    [InlineData("張華", "張〇華", Partial)]       // 〇 U+3007, also the numeral zero, is a mask in a name
    [InlineData("張〇華", "張〇華", Partial)]
    [InlineData("張文華", "張×華", Partial)]
    [InlineData("張○華", "張○○華", Partial)]
    [InlineData("張○華", "張○華", Partial)]
    [InlineData("張Ｏ華", "張O華", Partial)]
    [InlineData("張X華", "張x華", Partial)]
    [InlineData("張XX華", "張XX華", Partial)]
    [InlineData("UNKNOWN", "UNKNOWN", SubjectMissing)]
    [InlineData("00000000", "00000000", SubjectMissing)]
    [InlineData("N/A", "N/A", SubjectMissing)]
    [InlineData("NULL", "NULL", SubjectMissing)]
    [InlineData("A123456789", "A123456789", SubjectMissing)]
    [InlineData("張文華", "UNKNOWN", ProfileMissing)]
    [InlineData("張文華", "A123456789", ProfileMissing)]
    // o and ｏ, and a run of O/X next to a CJK character on one side only, are masks.
    [InlineData("張o華", "張ｏ華", Partial)]
    [InlineData("張ｘ華", "張x華", Partial)]
    [InlineData("陳XX", "陳xx", Partial)]
    [InlineData("林OO", "林ＯＯ", Partial)]
    [InlineData("張文華X", "張文華X", Partial)]
    [InlineData("X文華", "X文華", Partial)]
    [InlineData("XX文華", "XX文華", Partial)]    // a run at the start, read forward to the ideograph after it
    [InlineData("黃𥕢X", "黃𥕢X", Partial)]      // beside a supplementary-plane ideograph (a surrogate pair)
    [InlineData("張文華Xα", "張文華Xα", Partial)]  // a Greek letter is no Latin letter
    // Not masks: O and X are letters in a Latin-only name, and a short code is not a document number. Repeated identical
    // CJK characters are left as written.
    [InlineData("Oscar Xu", "OSCAR XU", Exact)]
    [InlineData("O'Connor", "O'CONNOR", Exact)]
    [InlineData("AB12", "AB12", Exact)]
    [InlineData("張張張", "張張張", Exact)]
    // A Latin word written beside the characters is no mask.
    [InlineData("王大明Oscar", "王大明Oscar", Exact)]
    [InlineData("Alex張文華", "Alex張文華", Exact)]
    [InlineData("張文華Xu", "張文華Xu", Exact)]
    [InlineData("Max王大明", "Max王大明", Exact)]
    [InlineData("林美玲Olivia", "林美玲Olivia", Exact)]
    // Latin Extended Additional, from its first letter Ḁ (U+1E00) to its last ỿ (U+1EFF), is Latin too.
    [InlineData("張文華XḀ", "張文華XḀ", Exact)]
    [InlineData("張文華Xỿ", "張文華Xỿ", Exact)]
    // Beside a supplementary-plane character that is no ideograph (an emoji), X stands next to no CJK character.
    [InlineData("王😀X", "王😀X", Exact)]
    public void A_masked_name_is_never_exact_and_a_value_that_is_not_a_name_is_missing(string subject, string profile, ComparisonStatus status) =>
        Assert.Equal(status, Compare(subject, profile).Status);

    [Theory]
    [InlineData("張文華", true)]
    [InlineData("Chang Wen-hua", true)]
    [InlineData("張○華", true)]                 // a masked name is a name, with an unknown character
    [InlineData("AB12", true)]
    [InlineData("", false)]
    [InlineData("-", false)]
    [InlineData("N/A", false)]
    [InlineData("無", false)]
    [InlineData("UNKNOWN", false)]
    [InlineData("NULL", false)]
    [InlineData("00000000", false)]
    [InlineData("1980/05/20", false)]
    [InlineData("A123456789", false)]
    [InlineData("P00123456", false)]
    [InlineData("AB-123456", false)]
    // A document number's form is one or two letters and six or more digits, nothing else;
    // the placeholder test is the whole name's.
    [InlineData("A-12345", true)]
    [InlineData("ABC123456", true)]
    [InlineData("Ou1Yang2Wen2Hua2Ming2", true)]
    [InlineData("Chang1Wen2Hua2", true)]
    [InlineData("Na Wen-Hua", true)]
    [InlineData("Hans Null", true)]
    [InlineData("Na", false)]
    [InlineData("None", false)]
    [InlineData("S1234567A", false)]
    [InlineData("A123456(A)", false)]
    [InlineData("A1234567(0)", false)]
    [InlineData("A123456AB", true)]
    public void Is_name_is_the_one_validity_check_of_a_name(string value, bool isName) =>
        Assert.Equal(isName, NameComparison.IsName(value));

    // The retrieval and document-number keys keep their own reading of ○ and of O between ideographs.
    [Fact]
    public void Masks_are_read_only_by_the_equality_test() =>
        Assert.Equal(("張華", "張O華"), (NameComparison.NameKey("張○華"), NameComparison.NameKey("張O華")));

    [Theory]                                // diacritic folding
    [InlineData("Nguyễn Văn Hùng", "Nguyễn Văn Hưng")]
    [InlineData("José", "Jose")]
    public void Match_only_after_diacritic_folding_is_disclosed(string subject, string profile)
    {
        Assert.Equal((Exact, NameComparison.DiacriticVariant), Compare(subject, profile));
        Assert.Equal((Exact, (string?)null), Compare(subject, subject));
    }

    // A kana voicing mark (U+3099, U+309A) makes another sound: no accent, never folded. Written decomposed or composed it
    // is one character.
    [Theory]
    [InlineData("ゴウダ", "コウダ", Partial, null)]
    [InlineData("パク", "ハク", Partial, null)]
    [InlineData("みすゞ", "みすゝ", Partial, null)]   // the voiced iteration marks ゞ ヾ keep their mark too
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

    // The Greek iota subscript is a mark whose upper case is the letter Ι.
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

    [Theory]                                // Đ has no Unicode decomposition, so it folds explicitly
    [InlineData("Đặng Văn Đức", "Dang Van Duc")]
    [InlineData("đặng văn đức", "DANG VAN DUC")]
    public void Vietnamese_d_with_stroke_folds_to_d_in_comparison_and_retrieval_keys(string subject, string profile)
    {
        Assert.Equal((Exact, NameComparison.DiacriticVariant), Compare(subject, profile));
        Assert.Equal("DANGVANDUC", NameComparison.NameKey(subject));
        Assert.Contains("DUCDANGVAN", NameComparison.NameKeys(subject));
    }

    [Fact]                                  // a name with no letters gives an empty key, which matches nothing
    public void Names_without_letters_are_never_exact() =>
        Assert.Equal((Partial, NameComparison.NotComparableCrossScript), Compare("、", "·"));

    [Theory]                                // name order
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

    [Theory]                                // romanization
    [InlineData("Zhang Wenhua", "Chang Wen-Hua")]
    [InlineData("Ouyang Xiu", "Ou-Yang Hsiu")]
    [InlineData("Chiang Ching-kuo", "Jiang Jingguo")]
    [InlineData("Lee Ming-Hui", "Li Minghui")]
    [InlineData("Hsueh Liou", "Syue Liu")]
    public void Romanization_segments_syllables_across_systems(string subject, string profile) =>
        Assert.Equal((Partial, Findings.RomanizationVariant), Compare(subject, profile));

    [Fact]
    public void Different_taiwanese_syllables_are_not_a_romanization_variant() =>
        Assert.NotEqual(Findings.RomanizationVariant, Compare("Chang Chih-Hung", "Chang Chi-Hung").Detail);

    [Fact]                                  // variant characters
    public void Opencc_one_to_one_characters_fold()
    {
        Assert.Equal((Exact, Findings.VariantCharacters), Compare("蒋经国", "蔣經國"));
        Assert.Equal(Partial, Compare("后志明", "後志明").Status);
        Assert.Equal(Partial, Compare("余志明", "餘志明").Status);
        Assert.Equal(Partial, Compare("涂志明", "塗志明").Status);
    }

    // The controlled variants: each pair folds, both ways, with VARIANT_CHARACTERS.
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
    [InlineData("为", "為")]                      // the table's simplified form reaches the same character
    [InlineData("麺", "麵")]
    public void Controlled_variant_pairs_fold_both_ways(string a, string b)
    {
        Assert.Equal((Exact, Findings.VariantCharacters), Compare($"林{a}明", $"林{b}明"));
        Assert.Equal((Exact, Findings.VariantCharacters), Compare($"林{b}明", $"林{a}明"));
    }

    // Kept apart: characters also written as names of their own (哲/喆, 梁/樑, 凌/淩, 岡/崗, 著/着, 妝/粧), and the surname 涂/塗.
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

    [Fact]                                  // similarity
    public void Cross_script_names_are_not_compared()
    {
        Assert.Equal((Partial, NameComparison.NotComparableCrossScript), Compare("張文華", "CHANG Wen-Hua"));
        Assert.StartsWith("NOT_IDENTICAL_AFTER_NORMALIZATION", NameComparison.CompareNames(["張文華", "CHANG Wen-Hua"], ["張文樺"]).Detail, StringComparison.Ordinal);
    }

    [Theory]                                // Winkler's published pairs; the window is half the longer string
    [InlineData("MARTHA", "MARHTA", 0.961)]
    [InlineData("DWAYNE", "DUANE", 0.840)]
    [InlineData("DIXON", "DICKSONX", 0.813)]
    [InlineData("HANNAH", "HANAHN", 0.942)]     // odd count of out-of-order matches: half a transposition counts
    [InlineData("ABCDEFGH", "ABXYZWVU", 0.5)]   // Jaro 0.5, shared prefix AB ignored below the boost threshold
    [InlineData("ABC", "ABC", 1.0)]
    [InlineData("ABC", "XYZ", 0.0)]
    [InlineData("", "ABC", 0.0)]
    public void Jaro_winkler_known_values(string a, string b, double expected) =>
        Assert.Equal(expected, Similarity.JaroWinkler(a, b), 3);

    [Fact]                                  // reading keys
    public void Reading_keys_meet_across_scripts()
    {
        var han = Romanization.ReadingKeys("陳水扁");
        Assert.Contains("CHENSHUIBIAN", han);
        Assert.Contains("CHENSHUIBIAN", Romanization.ReadingKeys("Chen Shui-bian"));
        Assert.NotEmpty(han.Intersect(Romanization.ReadingKeys("Shui-bian Chen")));
        Assert.Contains("ZENGGUOFAN", Romanization.ReadingKeys("曾國藩"));    // polyphone expanded
        Assert.InRange(Romanization.ReadingKeys("單單單單單").Count, 1, Romanization.MaxReadingKeys);
        Assert.Empty(Romanization.ReadingKeys("黃?明"));
        Assert.Empty(Romanization.ReadingKeys("Smith-Jones"));
    }

    [Theory]
    [InlineData("王○○", "王○○")]
    [InlineData("王ＯＯ", "王○○")]
    [InlineData("王OO", "王○○")]
    [InlineData("王〇明", "王○明")]
    [InlineData("王◯明", "王○明")]
    [InlineData("王●明", "王○明")]
    [InlineData("王×明", "王○明")]
    [InlineData("王大明", "王大明")]
    [InlineData("JOHN O", "JOHN O")]
    [InlineData("○○", "○○")]
    [InlineData("王O明A", "王O明A")]
    public void A_masked_name_writes_every_masking_character_as_one(string name, string expected) =>
        Assert.Equal(expected, CjkText.MaskedForm(name));

    // Reading keys (identity-adjudication.md#retrieval-modes): at most 64 a name. 那, 哪 and 咯 have four readings each
    // (4 × 4 × 4 = 64, all kept); with 呵 and 欸 (three each) instead of 咯, 那哪呵欸 has 4 × 4 × 3 × 3 = 144, the first 64 kept.
    [Theory]
    [InlineData("那哪咯", 64)]
    [InlineData("那哪呵欸", 64)]
    [InlineData("那哪呵", 48)]
    public void A_chinese_name_keeps_at_most_64_reading_keys(string name, int keys)
    {
        Assert.Equal(64, Romanization.MaxReadingKeys);
        var read = Romanization.ReadingKeys(name);
        Assert.Equal((keys, keys), (read.Count, read.Distinct().Count()));
    }

    [Theory]
    [InlineData("鍾仁聲", "鐘仁聲")]
    [InlineData("张家豪", "張家豪")]
    [InlineData("ＷＡＮＧ ＭＩＮＧ", "Wang Ming")]   // full-width Latin, NFKC
    public void Controlled_variants_and_NFKC_make_names_exact(string subject, string profile)
    {
        var (status, _) = NameComparison.CompareNames([subject], [profile]);
        Assert.Equal(Exact, status);
    }

    [Fact]
    public void Variant_match_is_disclosed_and_distinct_surnames_never_fold()
    {
        Assert.Equal((Exact, Findings.VariantCharacters), NameComparison.CompareNames(["鍾仁聲"], ["鐘仁聲"]));
        Assert.Equal((Exact, (string?)null), NameComparison.CompareNames(["鐘仁聲"], ["鐘仁聲"]));
        Assert.Equal(Partial, NameComparison.CompareNames(["涂志明"], ["塗志明"]).Status);
        Assert.Equal(Partial, NameComparison.CompareNames(["鍾仁聲"], ["鐘任聲"]).Status); // 仁/任 differ in reading and are not folded
    }

    [Theory]
    [InlineData("CHUNG JEN-SHENG", "Zhong Ren Sheng")]   // Taiwanese passport vs Hanyu Pinyin
    [InlineData("JHONG JENN SHENG", "Ren Sheng Zhong")]  // Tongyong-style spelling, given-first order
    [InlineData("Hsieh Chih-Hung", "XIE ZHI HONG")]       // Wade-Giles
    public void Romanization_variants_are_partial_and_disclosed(string subject, string profile) =>
        Assert.Equal((Partial, Findings.RomanizationVariant), NameComparison.CompareNames([subject], [profile]));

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
        Assert.Equal(3, Similarity.Levenshtein("KITTEN", "SITTING"));
        Assert.Equal(0.961, Similarity.JaroWinkler("MARTHA", "MARHTA"), 3);
    }

    [Fact]
    public void Name_similarity_exactly_at_the_threshold_is_similar()
    {
        // Five of six letters agree in place with a one-letter common prefix: Jaro-Winkler is exactly 0.90.
        Assert.Equal(NameComparison.NameSimilarityThresholdLatin, Similarity.JaroWinkler("KARINA", "KORINA"));
        Assert.Equal((Partial, "NOT_IDENTICAL_AFTER_NORMALIZATION（Jaro-Winkler 0.90，Levenshtein 1，SIMILAR）"),
            NameComparison.CompareNames(["KARINA"], ["KORINA"]));
    }

    // Across scripts the comparison never accepts a pair, so the search owes it nothing there (the reading tier is extra).
    [Theory]
    [InlineData("Chi-Wei Chang", "張池偉")]
    [InlineData("WENHUACHANG", "張文華")]
    public void A_romanized_name_against_chinese_characters_is_not_comparable_by_the_comparison(string searched, string listed) =>
        Assert.Equal((ComparisonStatus.Partial, NameComparison.NotComparableCrossScript), NameComparison.CompareNames([searched], [listed]));
}
