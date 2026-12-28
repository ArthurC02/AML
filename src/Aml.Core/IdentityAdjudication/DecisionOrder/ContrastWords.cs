namespace Aml.Core.IdentityAdjudication.DecisionOrder;

internal static class ContrastWords
{
    public const string SameDocumentAgrees = "同類證件相符";
    public const string SameDocumentDiffers = "同類證件不符";
    public const string FullBirthDateAgrees = "完整出生日期相符";

    public static string FullBirthDateApart(int years) => $"完整出生日期相差逾 {years} 年";

    private const string NationalIdsFarApart = "若有效身分證字號至少三個字元不同且與名單性別不矛盾";

    public const string NationalIdConflictDowngraded = $"{NationalIdsFarApart}：第一階段硬衝突 {ReasonCodes.NationalIdConflict}，因來源品質降級仍需覆核";

    public const string NationalIdConflict = $"{NationalIdsFarApart}：身分判斷為第一階段硬衝突 {ReasonCodes.NationalIdConflict}";

    public const string SourceQualityDowngraded = $"若{SameDocumentAgrees}：因來源品質降級仍需覆核 {ReasonCodes.SourceQualityDowngrade}";

    public static string DirectDocument(string label, string code) => $"若{label}：身分判斷為證件直接相符 {code}（MATCH）";

    public static string DirectNameBirth(string label, string code) => $"若{label}：身分判斷為姓名與出生日期直接相符 {code}（MATCH）";

    public static string DirectDocumentBirth(string label, string code) => $"若{label}：身分判斷為證件與完整出生日期直接相符 {code}（MATCH）";

    public static string MatchByWeight(string label, string code) => $"若{label}：身分判斷依比對權重為同一人 {code}（MATCH）";

    public static string NoMatchByWeight(string label, string code) => $"若{label}：身分判斷依比對權重為不是同一人 {code}（NO_MATCH）";

    public static string Stage3Row(string label, int row, string code) => $"若{label}：身分判斷移至第三階段第 {row} 列 {code}";

    public static string HardConflict(string label, string hard) => $"若{label}：身分判斷為第一階段硬衝突 {hard}";

    public static string StillReview(string label, string code) => $"若{label}：仍需覆核 {code}";
}
