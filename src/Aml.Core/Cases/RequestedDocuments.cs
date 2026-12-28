using System.ComponentModel;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases;

public sealed record RequestedDocument(
    [property: Description("網頁編號（正規化網址的 SHA-256）")] DocumentId DocumentId,
    [property: Description("網頁狀態：READ、REFUSED、FAILED、PENDING；沒有此編號的網頁時省略")] DocumentStatus? Status,
    [property: Description("網頁對案件的用途：PINNED 固定為案件輸入（網頁_<documentId>.json）並比對；DOCUMENT_NOT_READ 網頁 REFUSED、FAILED 或不存在；DOCUMENT_NOT_SETTLED 等待時限（CaseDocuments:MaxWaitMinutes）到時仍未讀完；仍在讀取時省略（PIN_CASE_DOCUMENTS 工作讀完後寫入新的 revision）")] DocumentOutcome? Use = null);

public static class RequestedDocuments
{
    public const string FileName = "網頁網址.json";

    public static bool IsFile(string name) => string.Equals(ProfileFileNames.LastSegment(name), FileName, StringComparison.OrdinalIgnoreCase);

    public static RequestedDocument Settled(DocumentId documentId, DocumentRecord? document) =>
        new(documentId, document?.Status, document is { Status: DocumentStatus.Read } ? DocumentOutcome.Pinned : DocumentOutcome.DocumentNotRead);

    public static RequestedDocument Unsettled(DocumentId documentId, bool waitOver) =>
        new(documentId, DocumentStatus.Pending, waitOver ? DocumentOutcome.DocumentNotSettled : null);

    public static IReadOnlyList<DocumentId> Pending(IReadOnlyList<RequestedDocument> documents) => [.. documents.Where(p => p.Use is null).Select(p => p.DocumentId)];

    public static int NotRead(IReadOnlyList<RequestedDocument>? documents) => (documents ?? []).Count(p => p.Use != DocumentOutcome.Pinned);

    public static IReadOnlyList<RequestedDocument> Merge(IReadOnlyList<RequestedDocument>? current, IReadOnlyList<RequestedDocument> settled)
    {
        var byId = settled.ToDictionary(p => p.DocumentId);
        var kept = (current ?? []).Select(p => byId.GetValueOrDefault(p.DocumentId) ?? p).ToList();
        var known = kept.Select(p => p.DocumentId).ToHashSet();
        return [.. kept, .. settled.Where(p => !known.Contains(p.DocumentId))];
    }
}
