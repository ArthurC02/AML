using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Addresses;

namespace Aml.Tests.Unit.SharedKernel;

/// <summary>Extraction and normalization rules (extraction-and-normalization.md) on minimal synthetic data.</summary>
[Unit(typeof(ChineseNumerals), typeof(SourceValues), typeof(TaiwanAddresses))]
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
    // Alpha-2 codes are upper case only; names and alpha-3 ignore case and width.
    [InlineData("jp", "", true)]
    [InlineData("in", "", true)]
    [InlineData("my", "", true)]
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
    [InlineData("TW", "TW")]
    [InlineData("TWN", "TW")]
    [InlineData("Taiwan", "TW")]
    [InlineData("Taiwan, Province of China", "TW")]
    [InlineData("台灣", "TW")]
    [InlineData("臺灣", "TW")]
    [InlineData("中華民國", "TW")]
    [InlineData("中華民國（臺灣）", "TW")]
    [InlineData("ROC", "TW")]
    [InlineData("Chinese Taipei", "TW")]
    [InlineData("Viet Nam", "VN")]
    [InlineData("VNM", "VN")]
    [InlineData("united states of america", "US")]
    [InlineData("Narnia", null)]
    [InlineData("Korea", null)]
    [InlineData("no", null)]
    public void Country_maps_iso_codes_names_and_taiwan_aliases_else_null(string raw, string? code) =>
        Assert.Equal(code, SourceValues.Country(raw));

    [Fact]
    public void Structured_taiwan_address_matches_across_old_names_and_full_width_digits()
    {
        Assert.Equal(TaiwanAddresses.Key("242台北縣新莊市中平里１２鄰中華路３５巷８號３樓"), TaiwanAddresses.Key("新北市新莊區中華路35巷8號3樓"));
        Assert.NotEqual(TaiwanAddresses.Key("新北市新莊區中華路35巷8號"), TaiwanAddresses.Key("新北市新莊區中華路35巷10號"));
        Assert.Null(TaiwanAddresses.Key("Thôn Example, Xã An Hòa"));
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
}
