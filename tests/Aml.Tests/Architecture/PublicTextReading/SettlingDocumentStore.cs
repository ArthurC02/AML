using System.Collections.Concurrent;
using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Ports;

namespace Aml.Tests.Architecture.PublicTextReading;

internal sealed class SettlingDocumentStore : IDocumentStore
{
    public ConcurrentDictionary<DocumentId, DocumentRecord> Documents { get; } = new();
    public ConcurrentQueue<int> Reads { get; } = new();

    public ConcurrentDictionary<DocumentId, DocumentStatus> ReceiptStatus { get; } = new();

    private int _polls;
    public int Polls => Volatile.Read(ref _polls);

    public Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct)
    {
        Reads.Enqueue(documentIds.Count);
        return Task.FromResult<IReadOnlyList<DocumentUnderJob>>([.. documentIds.Where(Documents.ContainsKey).Select(id => new DocumentUnderJob(Documents[id], new JobId("j-1"), new BatchId("b-1")))]);
    }

    public Task<IReadOnlyList<DocumentReceipt>> GetReceiptsAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct)
    {
        IReadOnlyList<DocumentReceipt> receipts = [.. documentIds.Where(Documents.ContainsKey).Select(id => Documents[id])
            .Select(p => new DocumentReceipt(p.DocumentId, p.Url, ReceiptStatus.TryRemove(p.DocumentId, out var said) ? said : p.Status, p.RequestedAt, p.Problem, p.FetchedAt))];
        Interlocked.Increment(ref _polls);
        return Task.FromResult(receipts);
    }

    public Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, TransientPeriod period, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct) => throw new NotSupportedException();
    public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct) => throw new NotSupportedException();
}
