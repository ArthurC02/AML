using System.ComponentModel;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PublicTextReading.Lookups;

/// <param name="From">Null: from the first document.</param>
public sealed record PersonsSought(IReadOnlyList<string> NameForms, int? BirthYear, IReadOnlyCollection<DocumentSource> Sources, int PageSize, LookupPosition? From = null);

public sealed record LookedUpPerson(
    [property: Description("人物所在的公開文件（裁判書或網頁）：網址、標題、擷取與發布日期、內容雜湊，裁判書另有 judgmentId；不含內文與其他人物")] PageRecord Document,
    [property: Description("文件所載的此人：姓名寫法、位置、所載年齡與出生日期、識別資料、法律階段與各讀取者的答案及引文、事件")] PagePerson Person);

/// <summary>Why a person missing from an answer may exist all the same (platform-contract.md#operations), in the order an answer lists them.</summary>
public enum LookupIncompleteness { MorePages, JudgmentsNotCollected, IndexRowUnreadable, PageNotRead, JudgmentsNotRead }

/// <summary>The days whose judgments, of the kinds and courts collected alone, a collection has taken in: each read, withdrawn or given up.</summary>
public sealed record JudgmentCoverage(
    [property: Description("已收集裁判書的起始日")] DateOnly From,
    [property: Description("已收集裁判書的最後一日；此日以前（含）的裁判書都已讀取、撤下或放棄讀取，仍在等候讀取的日子不計入")] DateOnly Through,
    [property: Description("上述期間內未能讀取的裁判書件數，含來源所列但無法解析的編號；其中所載的人物不在索引中，不為 0 時 incomplete 含 JUDGMENTS_NOT_READ")] int NotRead,
    [property: Description("所收集的裁判書種類：V 民事、M 刑事、A 行政、P 懲戒、C 憲法；只載於其他種類裁判書的人物不在查詢之列")] IReadOnlyList<string> Kinds,
    [property: Description("所收集的法院，各以三碼代號表示；空陣列表示所有法院，否則只載於其他法院裁判書的人物不在查詢之列")] IReadOnlyList<string> Courts);

public sealed record LookupCoverage(
    [property: Description("人物索引開始讀取的時間；此後才寫入的文件可能不在回答中")] DateTimeOffset IndexReadAt,
    [property: Description("索引讀取時裁判書的收集範圍；未查裁判書，或尚無完成的收集時省略")] JudgmentCoverage? Judgments);

/// <summary>One answer of a lookup. LeftOut: the persons of the documents it covers not returned because every value stated of them
/// is far from the birth year given. Incomplete: each cause once; empty when nobody can be missing. Next: null on the last.</summary>
public sealed record PersonsFound(IReadOnlyList<LookedUpPerson> Persons, int LeftOut, IReadOnlyList<LookupIncompleteness> Incomplete, LookupCoverage Coverage, LookupPosition? Next = null);

public static class PersonLookupCodes
{
    public const string NotReady = "LOOKUP_NOT_READY";
    public const string KindNotSupported = "LOOKUP_KIND_NOT_SUPPORTED";

    public static readonly (string Kind, string Code, string Name, string Description, string Rule, string Doc) NotReadyEntry =
        ("PROBLEM", NotReady, "人物索引無法載入", "公開資料平台的 lookupPersons：人物索引超過五分鐘未更新或尚未載入，而此次重新讀取失敗或逾時（503）；不以過期的索引回答。不需修改請求，稍後重送。", "LookupsEndpoints", "docs/feature/platform-contract.md#operations");

    public static readonly (string Kind, string Code, string Name, string Description, string Rule, string Doc) KindNotSupportedEntry =
        ("PROBLEM", KindNotSupported, "尚不查詢此類對象", "公開資料平台的 lookupPersons：subjectKind 為 LEGAL_PERSON，而索引只有裁判書與網頁所載的自然人，尚不查詢法人（422）；未進行查詢，不表示查無此法人。同一請求再送仍被拒絕。", "LookupsEndpoints", "docs/feature/platform-contract.md#operations");

    public static readonly IReadOnlyList<(string Kind, string Code, string Name, string Description, string Rule, string Doc)> All = [NotReadyEntry, KindNotSupportedEntry];
}
