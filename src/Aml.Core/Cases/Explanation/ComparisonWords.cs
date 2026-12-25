using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.Cases.Explanation;

internal static class ComparisonWords
{
    /// <summary>The nine comparison fields of the bank's screening specification, in its order.</summary>
    public static readonly IReadOnlyList<string> Fields =
        ["中文姓名", "英文姓名", "國籍／所在地國家", "年齡（出生日期）", "性別", "證件號碼／統編", "地址", "職業／任職機構", "其他可識別身分資訊"];

    public const string SameLocationCountry = "所在地國家相符";
    public const string DifferentLocationCountry = "所在地國家不同";
    public const string PageFirmFieldNotRead = "來源文件只列公司名稱，沒有此欄位，文件所列公司不讀取此欄位";

    public static string Located(string countries) => $"所在地 {countries}";

    public static string WithAge(PartialDate dob, int min, int max) => $"{dob}（{(min == max ? $"{max}" : $"{min}～{max}")} 歲）";

    public static string TaxNumber(string masked) => $"統編 {masked}";

    public static string ReferenceNumber(string masked) => $"參考號碼 {masked}";

    public static string RelatedTotal(int count) => $"共 {count} 筆";

    public static string Title(string title) => $"職稱 {title}";

    public static string EmployedBy(string name) => $"受僱於 {name}";

    public static string Position(string? title, string organization, PartialDate? from) =>
        $"{title}，{organization}" + (from is { } f ? $"（{f} 起）" : "");
}
