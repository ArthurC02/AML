using System.ComponentModel;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;

namespace Aml.Core.Cases.Conditions;

public enum ListType { Sanction, Pep, Rca, Sie, OfficialWantedList, OtherOfficialList, AdverseMedia, Unknown }

public enum ConditionStatus { Hit, NotHit, Unknown }

public enum ConditionBasis { Flag, CategoryMapping, Unmapped, DocumentReading, PageJudgment }

public enum AmlRelevance { Uncertain, Unrelated }

public sealed record ListedProfile(SourceProfile Profile, bool IsRca, ListFlags Flags);

public sealed record SourceCondition(
    [property: Description("名單類型")] ListType Type,
    [property: Description("條件狀態：HIT、NOT_HIT 或 UNKNOWN")] ConditionStatus Status,
    [property: Description("依據：旗標、類別對應或未對應")] ConditionBasis Basis,
    [property: Description("風險類別，見 /api/v1/codes")] IReadOnlyList<string> RiskCategories,
    [property: Description("法律階段")] LegalStage LegalStage,
    [property: Description("與洗錢資恐的關聯")] AmlRelevance? AmlRelevance,
    [property: Description("條件的理由碼")] IReadOnlyList<string> ReasonCodes,
    [property: Description("PEP 子類型，見 /api/v1/codes")] string? PepType = null,
    [property: Description("制裁計畫")] string? Program = null,
    [property: Description("管轄地")] string? Jurisdiction = null,
    [property: Description("法律階段的依據規則，見 /api/v1/codes")] string? LegalStageBasis = null,
    [property: Description("各讀取者讀出的法律階段：規則與每個設定的法律階段模型（回答缺值者無階段）；未設定模型時省略")] IReadOnlyList<StageReaderResult>? StageReaders = null)
{
    public bool IsRaised() => Status != ConditionStatus.NotHit;

    public bool IsUnrelatedAdverseMedia() => Type == ListType.AdverseMedia && AmlRelevance == Conditions.AmlRelevance.Unrelated;

    public bool StageAnswerMissing() => IsRaised() && Basis != ConditionBasis.DocumentReading && ReasonCodes.Contains(StageVote.ReaderNoAnswer);
}
