using Aml.Core.PublicTextReading.Documents;

namespace Aml.Tests;

public sealed class ScriptedDocuments : IPublicDocuments
{
    public Dictionary<DocumentId, DocumentRecord> Documents { get; } = [];
    public List<TimeSpan> Waits { get; } = [];

    public Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<DocumentReceipt>>([.. canonicalUrls.Select(u => new DocumentReceipt(DocumentId.Of(u), u, DocumentStatus.Pending, DateTimeOffset.UnixEpoch))]);

    public Task<DocumentRecord?> GetAsync(DocumentId documentId, CancellationToken ct) => Task.FromResult(Documents.GetValueOrDefault(documentId));

    public IAsyncEnumerable<SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait, CancellationToken ct)
    {
        Waits.Add(wait);
        return documentIds.Distinct().Where(id => Documents.GetValueOrDefault(id) is not { Status: DocumentStatus.Pending })
            .Select(id => new SettledDocument(id, Documents.GetValueOrDefault(id))).ToAsyncEnumerable();
    }
}
