using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IDocumentStore
{
    Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct);

    Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct);

    Task<IReadOnlyList<DocumentReceipt>> GetReceiptsAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct);

    Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, TransientPeriod period, CancellationToken ct);

    Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct);

    Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct);

    Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct);
}

public sealed record TransientPeriod(DateTimeOffset ExpiredBefore, DateTimeOffset Now);

public sealed record StoredDocument(DocumentReceipt Document, bool Kept);

public sealed record DocumentUnderJob(DocumentRecord Record, JobId? JobId, BatchId? BatchId);
