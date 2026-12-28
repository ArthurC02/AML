using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Report;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseReport))]
public class ComparedFieldTests
{
    private const string Customer = "客戶", Name = "中文姓名", Age = "年齡", Gender = "性別", Identifier = "證件號碼／統編", Address = "地址", Occupation = "職業或任職機構", Other = "其他可識別身分資訊";

    private static ComparedField Field(string item, ComparisonRow row, bool entity = false) => new(row, item, Customer) { OfAnEntity = entity };

    [Theory]
    [InlineData(Name, "張文華", "張文華", ComparisonStatus.Exact, null, "張文華，與本行客戶資料一致")]
    [InlineData(Name, "張文華", "章文華", ComparisonStatus.Exact, "VARIANT_CHARACTERS；NAME_ORDER_VARIANT", "與本行客戶資料一致（簡繁或異體字、姓名順序不同）：客戶 張文華；名單 章文華")]
    [InlineData("英文姓名（含拼音／順序）", "CHANG WEN-HUA", "Chang Wen-hua", ComparisonStatus.Exact, null, "Chang Wen-hua，與本行客戶資料一致")]
    [InlineData(Name, "張文華", "張文", ComparisonStatus.Partial, "NOT_IDENTICAL_AFTER_NORMALIZATION（Jaro-Winkler 0.91，Levenshtein 1，SIMILAR）", "不相同：客戶 張文華；名單 張文")]
    [InlineData("英文姓名（含拼音／順序）", "Chang Wen-hua", "Zhang Wenhua", ComparisonStatus.Partial, "ROMANIZATION_VARIANT", "部分一致（拼音系統差異）：客戶 Chang Wen-hua；名單 Zhang Wenhua")]
    [InlineData("英文姓名（含拼音／順序）", "Chang Wen-hua", "Чан", ComparisonStatus.Partial, "NOT_COMPARABLE_CROSS_SCRIPT", "無法比對（雙方姓名使用不同文字）：客戶 Chang Wen-hua；名單 Чан")]
    [InlineData("英文姓名（含拼音／順序）", null, "Chang Wen-hua", ComparisonStatus.SubjectMissing, null, "無法比對：本行客戶資料未記載英文姓名")]
    [InlineData(Age, "1980（45～46 歲）", null, ComparisonStatus.ProfileMissing, null, "無法比對：名單未記載年齡")]
    [InlineData(Age, "1980（45～46 歲）", null, ComparisonStatus.ProfileMissing, "AGE_DIFFERENCE_AT_REPORT", "不一致：名單未記載年齡（報導年齡不符）")]
    [InlineData(Age, "1980（45～46 歲）", null, ComparisonStatus.ProfileMissing, "NEWS_BIRTH_DATE_AGREES；AGE_DIFFERENCE_AT_REPORT", "無法比對：名單未記載年齡（新聞所載出生日期相符、報導年齡不符）")]
    [InlineData(Age, null, null, ComparisonStatus.SubjectMissing, null, "無法比對：本行客戶資料與名單都未記載年齡")]
    [InlineData(Age, "1980（45～46 歲）", null, ComparisonStatus.ProfileMissing, "UNPARSEABLE", "無法比對：名單所載年齡無法判讀，視同未記載")]
    [InlineData(Gender, null, "女", ComparisonStatus.SubjectMissing, "UNPARSEABLE", "無法比對：本行客戶資料所載性別無法判讀，視同未記載")]
    [InlineData("國籍／所在地國家", null, null, ComparisonStatus.SubjectMissing, "AMBIGUOUS", "無法比對：本行客戶資料或名單所載國籍／所在地國家無法判讀，視同未記載")]
    [InlineData(Age, "1980-05-20（46 歲）", "1970-03-05（56 歲）", ComparisonStatus.Conflict, "FULL_DOB_CONFLICT", "不一致（完整出生日期相差逾兩年）：客戶 1980-05-20（46 歲）；名單 1970-03-05（56 歲）")]
    [InlineData(Age, "1980-05-20（46 歲）", "1980（45～46 歲）", ComparisonStatus.Partial, "BIRTH_YEAR_MATCH_FULL_DATE_NOT_COMPARABLE", "部分一致（出生年相符，完整日期無法比對）：客戶 1980-05-20（46 歲）；名單 1980（45～46 歲）")]
    [InlineData("國籍／所在地國家", "TW；所在地 VN、CN", "KY", ComparisonStatus.Conflict, null, "不一致：客戶 台灣；所在地 越南、中國；名單 Cayman Islands")]
    [InlineData(Gender, "男", "女", ComparisonStatus.Conflict, null, "不一致：客戶 男；名單 女")]
    [InlineData(Identifier, "PASSPORT P12***78", "TW_NATIONAL_ID A12***789", ComparisonStatus.Uncertain, "NOT_COMPARABLE", "無法比對（證件類型或發證國不同）：客戶 護照 P12***78；名單 身分證字號 A12***789")]
    [InlineData(Identifier, "TW_NATIONAL_ID A12***788", "TW_NATIONAL_ID A12***789", ComparisonStatus.Conflict, "NATIONAL_ID_CONFLICT", "不一致（身分證字號不符）：客戶 身分證字號 A12***788；名單 身分證字號 A12***789")]
    [InlineData(Address, "臺北市某路1號", "臺北市某路2號", ComparisonStatus.Uncertain, "SOFT_DIFFERENCE（Jaccard 0.80，SIMILAR）", "無法判定（地址不完全相同，僅供參考）：客戶 臺北市某路1號；名單 臺北市某路2號")]
    [InlineData(Occupation, "工程師", "董事，某公司", ComparisonStatus.SubjectMissing, "NOT_COMPARABLE", "無法比對：雙方所載內容不同類或不完整，不能對照（客戶 工程師；名單 董事，某公司）")]
    [InlineData(Other, "配偶 許雅婷", "Wife 許雅婷", ComparisonStatus.Exact, "NOT_A_DOCUMENT；SAME_NAMED_RELATIVE:SPOUSE", "與本行客戶資料一致（同名關係人）：客戶 配偶 許雅婷；名單 Wife 許雅婷")]
    public void Every_status_is_said_in_words_with_the_values_or_the_side_that_lacks_one(string item, string? own, string? listed, ComparisonStatus status, string? difference, string said) =>
        Assert.Equal(said, Field(item, new(item == Identifier ? "證件號碼／統編" : item, own, listed, status, difference)).Answer);

    [Fact]
    public void A_note_follows_and_its_values_are_not_said_twice()
    {
        Assert.Equal("與本行客戶資料一致：客戶 台灣；所在地 台灣；名單 台灣；所在地 美國；所在地國家不同", Field("國籍／所在地國家", new("國籍／所在地國家", "TW；所在地 TW", "TW；所在地 US", ComparisonStatus.Exact, null, "所在地國家不同")).Answer);
        Assert.Equal("部分一致（出生日期在兩年容許內相符）；客戶 1980-05-20、名單 1980-05-25，相差 5 天，未逾 2 年，依出生日期容許規則視為相符", Field(Age, new("年齡（出生日期）", "1980-05-20（46 歲）", "1980-05-25（46 歲）",
            ComparisonStatus.Partial, "DOB_AGREES_WITHIN_TOLERANCE", "客戶 1980-05-20、名單 1980-05-25，相差 5 天，未逾 2 年，依出生日期容許規則視為相符")).Answer);
    }

    [Fact]
    public void An_age_or_a_gender_is_not_asked_of_an_organisation()
    {
        Assert.Equal("不適用：名單對象不是自然人", Field(Gender, new("性別", null, null, ComparisonStatus.SubjectMissing, null), entity: true).Answer);
        Assert.Equal("無法比對：本行客戶資料與名單都未記載地址", Field(Address, new("地址", null, null, ComparisonStatus.SubjectMissing, null), entity: true).Answer);
    }
}
