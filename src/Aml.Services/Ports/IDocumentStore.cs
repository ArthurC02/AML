using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IDocumentStore
{
    Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct);

    Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct);

    Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, DateTimeOffset now, CancellationToken ct);

    Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct);

    Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct);

    Task<int> RemoveExpiredAsync(DateTimeOffset requestedBefore, CancellationToken ct);

    Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct);
}

public sealed record StoredDocument(DocumentReceipt Document, bool Kept);

public sealed record DocumentUnderJob(DocumentRecord Record, JobId? JobId, EventScores? EventScores = null)
{
    public bool StoredBy(JobId job) => JobId == job && Record.Status is DocumentStatus.Read or DocumentStatus.Refused;
}
