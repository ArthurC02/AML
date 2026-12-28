using System.Text;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.Cases.Explanation;

internal static class ComparisonWords
{
    public const string ChineseName = "中文姓名";
    public const string EnglishName = "英文姓名";
    public const string Country = "國籍／所在地國家";
    public const string Age = "年齡（出生日期）";
    public const string Gender = "性別";
    public const string Identifier = "證件號碼／統編";
    public const string Address = "地址";
    public const string Occupation = "職業／任職機構";
    public const string Other = "其他可識別身分資訊";

    public const string FieldsInOrder = $"{ChineseName}、{EnglishName}、{Country}、{Age}、{Gender}、{Identifier}、{Address}、{Occupation}、{Other}";

    public const string SameLocationCountry = "所在地國家相符";
    public const string DifferentLocationCountry = "所在地國家不同";
    public const string DocumentFirmFieldNotRead = "來源文件只列公司名稱，沒有此欄位，文件所列公司不讀取此欄位";

    public static string Located(string countries) => $"所在地 {countries}";

    public static string WithAge(PartialDate dob, int min, int max) => $"{dob}（{(min == max ? $"{max}" : $"{min}～{max}")} 歲）";

    public const string TaxNumber = "統編";
    public const string ReferenceNumber = "參考號碼";
    public const string Title = "職稱";
    public const string EmployedBy = "受僱於";

    public static readonly CompositeFormat RelatedTotal = CompositeFormat.Parse("共 {0} 筆");

    public static string Position(string? title, string organization, string period) => (title is null ? "" : $"{title}，") + organization + period;

    public static string Period(PartialDate? from, PartialDate? to) => (from, to) switch
    {
        (null, null) => "",
        ({ } start, null) => $"（{start} 起）",
        (null, { } end) => $"（至 {end}）",
        ({ } start, { } end) => $"（{start} 至 {end}）",
    };
}
