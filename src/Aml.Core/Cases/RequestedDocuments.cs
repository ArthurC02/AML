using System.ComponentModel;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases;

public sealed record RequestedDocument(
    [property: Description("網頁編號（正規化網址的 SHA-256）")] DocumentId DocumentId,
    [property: Description("網頁狀態：READ、REFUSED、FAILED、PENDING；沒有此編號的網頁時省略")] DocumentStatus? Status,
    [property: Description("網頁對案件的用途：PINNED 固定為案件輸入（網頁_<documentId>.json）並使用；NOT_THE_ARTICLE 名單來源網址轉到另一頁，不使用；DOCUMENT_NOT_READ 網頁 REFUSED、FAILED、不存在或須訂閱者登入；DOCUMENT_NOT_SETTLED 等待時限（CaseDocuments:MaxWaitMinutes）到時仍未讀完；仍在讀取時省略（PIN_CASE_DOCUMENTS 工作讀完後寫入新的 revision）")] DocumentOutcome? Use = null,
    [property: Description("仍在讀取時，案件要求此網頁的時間，等待時限由此起算；已有結果時省略")] DateTimeOffset? AskedAt = null,
    [property: Description("公開資料平台無法使用而尚未送出讀取的網址，由 PIN_CASE_DOCUMENTS 工作送出；等待時限到時仍未送出者保留，供案件繼續時送出；已送出或已有結果時省略")][property: Sensitivity(Sensitivity.Personal)] string? Url = null)
{
    public static RequestedDocument Asked(string canonicalUrl, DateTimeOffset now) => new(DocumentId.Of(canonicalUrl), DocumentStatus.Pending, AskedAt: now, Url: canonicalUrl);

    public RequestedDocument NotSettled() => this with { Use = DocumentOutcome.DocumentNotSettled, AskedAt = null };

    public RequestedDocument AskedAgain(DateTimeOffset now) => Use is null or DocumentOutcome.DocumentNotSettled ? this with { Use = null, AskedAt = now } : this;

    internal RequestedDocument As(DocumentRecord page, bool ofProfile)
    {
        var use = ofProfile && !page.IsPageAskedFor() ? DocumentOutcome.NotTheArticle : DocumentOutcome.Pinned;
        return new(DocumentId, page.Status, page.OpensOnlyWithLogin() ? DocumentOutcome.DocumentNotRead : use);
    }
}

public static class RequestedDocuments
{
    public static RequestedDocument Settled(DocumentId documentId, DocumentRecord? document) =>
        new(documentId, document?.Status, document is { Status: DocumentStatus.Read } ? DocumentOutcome.Pinned : DocumentOutcome.DocumentNotRead);

    public static IReadOnlyList<RequestedDocument> Pending(IReadOnlyList<RequestedDocument>? documents) => [.. (documents ?? []).Where(p => p.Use is null)];

    public static IReadOnlyList<RequestedDocument> Merge(IReadOnlyList<RequestedDocument>? current, IReadOnlyList<RequestedDocument> settled)
    {
        var byId = settled.ToDictionary(p => p.DocumentId);
        var kept = (current ?? []).Select(p => byId.GetValueOrDefault(p.DocumentId) ?? p).ToList();
        var known = kept.Select(p => p.DocumentId).ToHashSet();
        return [.. kept, .. settled.Where(p => !known.Contains(p.DocumentId))];
    }
}
