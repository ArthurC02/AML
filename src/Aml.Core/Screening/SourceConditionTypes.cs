using System.ComponentModel;

namespace Aml.Core.Screening;

/// <summary>Bank list types (docs/decisions.md#sources-and-list-types). UNKNOWN: an unmapped source category, left for the reviewer.</summary>
public enum ListType { Sanction, Pep, Rca, Sie, OfficialWantedList, OtherOfficialList, AdverseMedia, BankInternalList, Unknown }

public enum ConditionStatus { Hit, NotHit, Unknown }

public enum ConditionBasis { Flag, CategoryMapping, Unmapped, PageReading }

public enum LegalStage { Unknown, Alleged, Indicted, Wanted, Convicted, Acquitted, Dismissed }

public enum AmlRelevance { Uncertain, Related, Unrelated }

/// <summary>SourceConditionResult (pipeline-api-and-batch.md#sourceconditionresult). Independent of identity.</summary>
public sealed record SourceCondition(
    [property: Description("名單類型")] ListType Type,
    [property: Description("條件狀態：HIT、NOT_HIT 或 UNKNOWN")] ConditionStatus Status,
    [property: Description("依據：旗標、類別對應或未對應")] ConditionBasis Basis,
    [property: Description("風險類別，見 /api/codes")] IReadOnlyList<string> RiskCategories,
    [property: Description("法律階段")] LegalStage LegalStage,
    [property: Description("與洗錢資恐的關聯")] AmlRelevance? AmlRelevance,
    [property: Description("名單條件規則版本")] string PolicyVersion,
    [property: Description("條件的理由碼")] IReadOnlyList<string> ReasonCodes,
    [property: Description("PEP 子類型，見 /api/codes")] string? PepType = null,
    [property: Description("制裁計畫")] string? Program = null,
    [property: Description("管轄地")] string? Jurisdiction = null,
    [property: Description("法律階段的依據規則，見 /api/codes")] string? LegalStageBasis = null,
    [property: Description("各讀取者讀出的法律階段：規則與每個設定的法律階段模型（回答缺值者無階段）；未設定模型時省略")] IReadOnlyList<StageReaderResult>? StageReaders = null);

/// <summary>What one reader of the attached news read as the Profile person's legal stage (watchlist-and-adverse-information.md#three-readers).</summary>
public sealed record StageReaderResult(
    [property: Description("讀取者：rules（規則）、classifier（階段分類模型）、llm（大型語言模型）或 second-look（第二次判讀）")] string Reader,
    [property: Description("此讀取者讀出的法律階段；模型回答缺值時省略（STAGE_READER_NO_ANSWER），與回答 UNKNOWN 不同")] LegalStage? Stage,
    [property: Description("規則的依據，見 /api/codes；僅 rules 有")] string? Basis = null,
    [property: Description("模型引用的原文；沒有引文時省略")] string? Quote = null,
    [property: Description("去除空白後，引文是否出現在新聞原文中；沒有引文時省略")] bool? QuoteInText = null,
    [property: Description("讀的是第幾則附加新聞（依附加新聞順序，從 1 起）；只有一則時省略")] int? Item = null,
    [property: Description("第二次判讀適用的不一致類型；僅 second-look 有，見 /api/codes")] string? Pattern = null,
    [property: Description("第二次判讀的原文查核結果；僅 second-look 有，見 /api/codes")] string? Outcome = null);
