using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PublicTextReading.Documents;

public interface IDocumentSubmission
{
    Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct);
}

public interface IPublicDocuments : IDocumentSubmission
{
    IAsyncEnumerable<SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait, CancellationToken ct);

    public const int MaxWaitedDocumentIds = 500;

    public static void CheckWaited(int distinctIds, TimeSpan wait)
    {
        if (wait > TimeSpan.Zero && distinctIds > MaxWaitedDocumentIds)
            throw new ArgumentException($"A wait is asked for at most {MaxWaitedDocumentIds} page ids.", nameof(distinctIds));
    }
}

public sealed record SettledDocument(DocumentId DocumentId, DocumentRecord? Record)
{
    public EventScores? EventScores { get; init; }
}
