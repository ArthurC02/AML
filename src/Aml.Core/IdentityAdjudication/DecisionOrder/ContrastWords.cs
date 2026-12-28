using Aml.Core.IdentityAdjudication.PairEvidence.Parameters;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.DecisionOrder;

internal static class ContrastWords
{
    private const string SameDocumentAgrees = "同類證件相符";
    private const string SameDocumentDiffers = "同類證件不符";
    private const string FullBirthDateAgrees = "完整出生日期相符";

    private static readonly string FullBirthDateApart = $"完整出生日期相差逾 {IdentityParameters.DobToleranceYears} 年";

    private const string NationalIdsFarApart = "有效身分證字號至少三個字元不同且與名單性別不矛盾";

    public static string Assumed(EvidenceGroup field, Assumption assumption) => (field, assumption) switch
    {
        (EvidenceGroup.IdentityDocument, Assumption.Agree) => SameDocumentAgrees,
        (EvidenceGroup.IdentityDocument, _) => SameDocumentDiffers,
        (_, Assumption.Agree) => FullBirthDateAgrees,
        _ => FullBirthDateApart,
    };

    public static string Assumed(WouldChangeIf change) => change is { Field: EvidenceGroup.IdentityDocument, Assumption: Assumption.Conflict, ReasonCode: ReasonCodes.NationalIdConflict }
        ? NationalIdsFarApart : Assumed(change.Field, change.Assumption);

    public const string NationalIdConflictDowngraded = $"若{NationalIdsFarApart}：第一階段硬衝突 {ReasonCodes.NationalIdConflict}，因來源品質降級仍需覆核";

    public const string NationalIdConflict = $"若{NationalIdsFarApart}：身分判斷為第一階段硬衝突 {ReasonCodes.NationalIdConflict}";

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
