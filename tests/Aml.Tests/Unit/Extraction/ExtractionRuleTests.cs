using Aml.Core.Identity;
using Aml.Core.Normalization;
using Aml.Core.PublicText;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Tests.Unit.Extraction;

/// <summary>Extraction and normalization rules (extraction-and-normalization.md) on minimal synthetic data.</summary>
public class ExtractionRuleTests
{
    [Theory]
    [InlineData("四十四", 44)]
    [InlineData("廿二", 22)]
    [InlineData("卅一", 31)]
    [InlineData("十", 10)]
    [InlineData("十二", 12)]
    [InlineData("一百零二", 102)]
    [InlineData("44", 44)]
    [InlineData("七八十", null)]
    [InlineData("二三", null)]
    public void Chinese_numerals_parse_to_one_number_or_none(string text, int? expected) =>
        Assert.Equal(expected, ChineseNumerals.Parse(text));

    [Theory]
    [InlineData("張文華今年四十五歲", 45)]
    [InlineData("廿二歲的張文華", 22)]
    [InlineData("張文華（45足歲）", 45)]
    [InlineData("張文華（男，45歲）", 45)]
    [InlineData("張文華（女、四十五歲）", 45)]
    [InlineData("張文華現年45周歲", 45)]
    [InlineData("Chang Wen-Hua, aged 45, was indicted", 45)]
    [InlineData("the 45-year-old Chang Wen-Hua", 45)]
    [InlineData("Chang Wen-Hua, 45 years old, was indicted", 45)]
    [InlineData("张文华（45岁）涉嫌诈骗", 45)]
    [InlineData("張文華（1歲）", 1)]
    [InlineData("張文華（120歲）", 120)]
    [InlineData("王大同、張文華分別為44歲、45歲", 45)]
    [InlineData("張文華與王大同分別44、45歲", 44)]
    public void Stated_ages_in_every_counted_form(string text, int expected) =>
        Assert.Equal(expected, StatedAges.FindStatedAge(text, ["張文華", "张文华", "Chang Wen-Hua"]));

    [Theory]                                // an age needs its unit and lies from 1 to 120; anything else is no age
    [InlineData("被告張文華(1)涉嫌詐欺遭起訴。")]  // a bare number after a name: a count or a note, not an age
    [InlineData("被告張文華(0)涉嫌詐欺遭起訴。")]
    [InlineData("被告張文華(999)涉嫌詐欺遭起訴。")]
    [InlineData("Chang Wen-Hua (45) was indicted")]
    [InlineData("張文華（0歲）涉嫌詐欺")]           // below 1
    [InlineData("張文華（121歲）涉嫌詐欺")]         // above 120
    [InlineData("張文華（200歲）涉嫌詐欺")]
    [InlineData("張文華（999歲）涉嫌詐欺")]
    [InlineData("王大同、張文華分別為44、45")]       // a respectively list without a unit
    public void Numbers_that_are_not_ages_are_no_stated_age(string text) =>
        Assert.Null(StatedAges.FindStatedAge(text, ["張文華", "Chang Wen-Hua"]));

    [Theory]
    [InlineData("張文華七八十歲")]           // approximation
    [InlineData("張文華20多歲")]             // range
    [InlineData("未滿18歲的張文華")]          // threshold
    [InlineData("被害人平均年齡65歲，張文華否認")] // statistic, not adjacent
    [InlineData("王大同、李四分別為44歲、45歲")]  // the Profile person is not among them
    [InlineData("李小四（男，45歲）與張文華涉詐欺")] // another person's bracket
    public void Approximations_thresholds_and_other_people_are_not_stated_ages(string text) =>
        Assert.Null(StatedAges.FindStatedAge(text, ["張文華"]));

    [Theory]
    [InlineData("未提供")]
    [InlineData("不詳")]
    [InlineData("無")]
    [InlineData("N/A")]
    [InlineData("—")]
    [InlineData("－")]
    public void Text_meaning_only_no_data_is_missing(string text) => Assert.Null(SourceValues.NullIfPlaceholder(text));

    [Theory]                                // source-flag table; words in any letter case
    [InlineData("是", FlagValue.Yes)]
    [InlineData("Yes", FlagValue.Yes)]
    [InlineData("yes", FlagValue.Yes)]
    [InlineData("TRUE", FlagValue.Yes)]
    [InlineData("true", FlagValue.Yes)]
    [InlineData("Checked", FlagValue.Yes)]
    [InlineData("v", FlagValue.Yes)]
    [InlineData(" ✓ ", FlagValue.Yes)]
    [InlineData("否", FlagValue.No)]
    [InlineData("不是", FlagValue.No)]
    [InlineData("no", FlagValue.No)]
    [InlineData("False", FlagValue.No)]
    [InlineData("OFF", FlagValue.No)]
    [InlineData("0", FlagValue.No)]
    [InlineData(null, FlagValue.Missing)]
    [InlineData("", FlagValue.Missing)]
    [InlineData("–", FlagValue.Missing)]
    [InlineData("－", FlagValue.Missing)]
    [InlineData("n/a", FlagValue.Missing)]
    [InlineData("待確認", FlagValue.Unparseable)]
    [InlineData("yess", FlagValue.Unparseable)]
    public void Flag_cells_read_by_the_source_flag_table(string? raw, FlagValue expected) =>
        Assert.Equal(expected, SourceValues.Flag(raw));

    [Theory]                                // two rows of one Profile, merged flag by flag, in either order
    [InlineData(FlagValue.Yes, FlagValue.Yes, FlagValue.Yes)]
    [InlineData(FlagValue.Yes, FlagValue.No, FlagValue.Yes)]
    [InlineData(FlagValue.Yes, FlagValue.Unparseable, FlagValue.Yes)]
    [InlineData(FlagValue.Yes, FlagValue.Missing, FlagValue.Yes)]
    [InlineData(FlagValue.Unparseable, FlagValue.Unparseable, FlagValue.Unparseable)]
    [InlineData(FlagValue.Unparseable, FlagValue.No, FlagValue.Unparseable)]
    [InlineData(FlagValue.Unparseable, FlagValue.Missing, FlagValue.Unparseable)]
    [InlineData(FlagValue.No, FlagValue.No, FlagValue.No)]
    [InlineData(FlagValue.No, FlagValue.Missing, FlagValue.No)]
    [InlineData(FlagValue.Missing, FlagValue.Missing, FlagValue.Missing)]
    public void Merged_rows_take_yes_then_unparseable_then_no_then_missing(FlagValue a, FlagValue b, FlagValue expected)
    {
        foreach (var (x, y) in new[] { (a, b), (b, a) })
            Assert.Equal(new ListFlags(expected, expected, expected, expected), ListFlags.Merge([new(x, x, x, x), new(y, y, y, y)]));
    }

    [Fact]
    public void Merge_keeps_each_flag_separate() =>
        Assert.Equal(new ListFlags(FlagValue.Yes, FlagValue.Unparseable, FlagValue.No, FlagValue.Missing),
            ListFlags.Merge([new(FlagValue.Yes, FlagValue.No, FlagValue.Missing, FlagValue.Missing), new(FlagValue.No, FlagValue.Unparseable, FlagValue.No, FlagValue.Missing)]));

    [Theory]
    [InlineData("未提供（居住國臺灣）")]
    [InlineData("無錫市")]
    [InlineData("無業")]
    [InlineData("無國籍")]
    public void Text_with_content_is_a_value(string text) => Assert.Equal(text, SourceValues.NullIfPlaceholder(text));

    [Theory]
    [InlineData(" NA ", "", false)]
    [InlineData("ＮＡ", "", false)]
    [InlineData("N/A", "", false)]
    [InlineData("國家: [NA] Not Available", "", false)]
    [InlineData("NO", "", true)]
    [InlineData("國家: [XX] Unknown", "", true)]
    [InlineData("[na] Namibia", "NA", false)]
    [InlineData("國家：[ＮＯ] Norway", "NO", false)]
    [InlineData("國籍：日本", "JP", false)]
    [InlineData("Taiwan, Japan", "TW|JP", false)]
    [InlineData("ＴＷ／ＪＰ", "TW|JP", false)]
    [InlineData("台灣, 日本", "TW|JP", false)]
    // h068 (review 067 problem 4): alpha-2 codes are upper case only; names and alpha-3 ignore case and width.
    [InlineData("jp", "", true)]
    [InlineData("in", "", true)]
    [InlineData("id", "", true)]
    [InlineData("it", "", true)]
    [InlineData("is", "", true)]
    [InlineData("at", "", true)]
    [InlineData("my", "", true)]
    [InlineData("mr", "", true)]
    [InlineData("ＴＷ／ｊｐ", "TW", true)]
    [InlineData("ｊｐｎ", "JP", false)]
    [InlineData("japan", "JP", false)]
    // The whole cell first; a piece is split on a comma only when every part is a country.
    [InlineData("Korea, Republic of", "KR", false)]
    [InlineData("Taiwan; Korea, Republic of", "TW|KR", false)]
    [InlineData("Taiwan，Japan", "TW|JP", false)]
    [InlineData("Taiwan、Japan", "TW|JP", false)]
    [InlineData("Taiwan, Atlantis", "", true)]
    [InlineData("Taiwan, NA", "TW", false)]
    [InlineData("Taiwan, -", "TW", false)]
    [InlineData("Taiwan, N/A", "TW", false)]
    [InlineData("Taiwan, Japan, N/A", "TW|JP", false)]
    // A bracketed code followed by a different country name is ambiguous.
    [InlineData("[TW] Japan", "", true)]
    [InlineData("[TW] Taiwan", "TW", false)]
    public void Country_cells_keep_only_resolved_values(string raw, string expected, bool ambiguous)
    {
        var (codes, unclear) = SourceValues.CountryValues(raw);
        Assert.Equal((expected, ambiguous), (string.Join("|", codes), unclear));
    }

    [Theory]
    [InlineData("台中縣大里市中興路二段十二號五樓", "臺中市大里區中興路2段12號5樓")]
    [InlineData("桃園縣中壢市中正路１００號", "桃園市中壢區中正路100號")]
    [InlineData("高雄縣鳳山市光復路一段3號", "高雄市鳳山區光復路1段3號")]
    [InlineData("台南縣永康鄉中華路5號", "臺南市永康區中華路5號")]
    [InlineData("桃園縣平鎮市中豐路1號", "桃園市平鎮區中豐路1號")]  // townships whose own name holds 市, 鄉 or 鎮
    [InlineData("臺南縣新市鄉中山路2號", "臺南市新市區中山路2號")]
    [InlineData("臺南縣左鎮鄉中正路3號", "臺南市左鎮區中正路3號")]
    public void Merged_counties_and_chinese_numerals_normalize(string raw, string expected)
    {
        var (normalized, finding) = TaiwanAddresses.Normalize(raw);
        Assert.Equal((expected, Findings.HistoricalAdminDivision), (normalized, finding));
    }

    [Fact]
    public void Road_names_with_numerals_are_left_alone()
    {
        Assert.Equal(("臺北市八德路3段12號", (string?)null), TaiwanAddresses.Normalize("臺北市八德路三段十二號"));
        Assert.Equal(TaiwanAddresses.Key("臺北市中山區中山北路二段5號"), TaiwanAddresses.Key("台北市中山區中山北路2段５號"));
    }

    [Fact]
    public void A_district_whose_name_holds_a_district_suffix_keys_whole() =>
        Assert.Equal("桃園市|平鎮區|中豐路||||1號||", TaiwanAddresses.Key("桃園縣平鎮市中豐路1號"));

    [Fact]
    public void Same_other_identifier_is_low_support_and_a_different_one_never_conflicts()
    {
        var same = EvidenceBuilder.OtherIdentifierEvidence("B123456780", [new OtherIdentifier("Reference", "B123456780")]);
        Assert.Equal((Direction.Support, Strength.Low), (same!.Direction, same.Strength));
        var other = EvidenceBuilder.OtherIdentifierEvidence("B123456780", [new OtherIdentifier("Reference", "C999999999")]);
        Assert.Equal((Direction.Neutral, ComparisonStatus.Uncertain), (other!.Direction, other.Status));
        Assert.Equal(ComparisonStatus.ProfileMissing, EvidenceBuilder.OtherIdentifierEvidence("B123456780", [])!.Status);
        Assert.Null(EvidenceBuilder.OtherIdentifierEvidence(null, []));
    }
}
