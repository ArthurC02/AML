using System.Collections.Concurrent;
using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Ports;

namespace Aml.Tests.Architecture.PublicTextReading;

internal sealed class SettlingDocumentStore : IDocumentStore
{
    public ConcurrentDictionary<DocumentId, DocumentRecord> Documents { get; } = new();
    public ConcurrentQueue<int> Reads { get; } = new();

    public Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct)
    {
        IReadOnlyList<DocumentUnderJob> documents = [.. documentIds.Where(Documents.ContainsKey).Select(id => new DocumentUnderJob(Documents[id], new JobId("j-1"), new BatchId("b-1")))];
        Reads.Enqueue(documentIds.Count);
        return Task.FromResult(documents);
    }

    public Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, DateTimeOffset now, CancellationToken ct) => throw new NotSupportedException();
    public Task<int> RemoveExpiredAsync(DateTimeOffset requestedBefore, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct) => throw new NotSupportedException();
    public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct) => throw new NotSupportedException();
}
