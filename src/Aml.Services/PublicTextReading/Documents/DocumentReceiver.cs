using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;

namespace Aml.Services.PublicTextReading.Documents;

public abstract record DocumentWaits
{
    public static readonly TimeSpan MaxDocumentWait = TimeSpan.FromSeconds(300);

    public TimeSpan MaxWait { get; init; } = TimeSpan.FromMinutes(60);

    public TimeSpan DocumentWait { get; init; } = TimeSpan.FromSeconds(30);

    protected void ValidateWaits(TimeSpan batchTimeout, string section)
    {
        if (MaxWait <= TimeSpan.Zero) throw new InvalidOperationException($"{section}:MaxWaitMinutes must be above zero.");
        if (DocumentWait < TimeSpan.Zero || DocumentWait > batchTimeout / 2 || DocumentWait > MaxDocumentWait || DocumentWait.Ticks % TimeSpan.TicksPerSecond != 0)
            throw new InvalidOperationException($"{section}:DocumentWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.");
    }
}

public static class DocumentReceiving
{
    public static async Task<IReadOnlyList<ReceivedUrl>> ReceiveAsync(this IDocumentSubmission documents, IReadOnlyList<string?> urls, CancellationToken ct)
    {
        var read = urls.Select(PageUrl.Read).ToList();
        var submitted = new Queue<DocumentReceipt>(await documents.SubmitAsync([.. read.Where(r => r.Canonical is not null).Select(r => r.Canonical!)], ct).ConfigureAwait(false));
        return [.. read.Select(r => r.Canonical is null ? new ReceivedUrl(null, r.Broken) : new ReceivedUrl(submitted.Dequeue(), null))];
    }

    public static async Task<Dictionary<DocumentId, DocumentRecord?>> SettleAsync(this IPublicDocuments documents, IEnumerable<DocumentId> documentIds, TimeSpan wait, CancellationToken ct)
    {
        var found = new Dictionary<DocumentId, DocumentRecord?>();
        var parts = documentIds.Distinct().Chunk(IPublicDocuments.MaxWaitedDocumentIds)
            .Select((part, i) => documents.GetAllAsync(part, i == 0 ? wait : TimeSpan.Zero, ct)).ToAsyncEnumerable();
        await foreach (var each in parts.SelectMany(part => part).ConfigureAwait(false)) found[each.DocumentId] = each.Record;
        return found;
    }
}

public sealed class DocumentsPendingException : Exception
{
    public DocumentsPendingException(string errorCode) : base(errorCode) { }
}

public sealed class DocumentReceiver(IDocumentStore store, TimeProvider clock, bool transient = false) : IPublicDocuments
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);

    public static readonly TimeSpan TransientFor = TimeSpan.FromHours(2);

    public async Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct)
    {
        if (canonicalUrls.Count == 0) return [];
        var now = clock.GetUtcNow();
        var asked = canonicalUrls.Select(url => new DocumentReceipt(DocumentId.Of(url), url, DocumentStatus.Pending, now)).ToList();
        var distinct = asked.DistinctBy(d => d.DocumentId).ToList();
        var stored = await store.SubmittedAsync([.. distinct.Select(d => d.DocumentId)], transient, now, ct).ConfigureAwait(false);
        var answers = stored.Where(s => Reused(s, now)).ToDictionary(s => s.Document.DocumentId, s => s.Document);
        List<(DocumentReceipt, NewJob)> fetches = [.. distinct.Where(d => !answers.ContainsKey(d.DocumentId)).Select(d => (d, PageFetcher.Job(d)))];
        var queued = fetches.Count == 0 ? [] : await store.QueueAsync(fetches, transient, ct).ConfigureAwait(false);
        foreach (var document in queued) answers[document.DocumentId] = document;
        return [.. asked.Select(d => answers[d.DocumentId])];
    }

    private static bool Reused(StoredDocument stored, DateTimeOffset now) =>
        stored is { Document: { Status: not DocumentStatus.Pending, FetchedAt: { } at } document } && ((stored.Kept && document.Status == DocumentStatus.Read) || now - at < MaxAge);

    public async Task<DocumentRecord?> GetAsync(DocumentId documentId, CancellationToken ct) => (await store.GetAsync(documentId, ct).ConfigureAwait(false))?.Record;

    public const int DocumentsPerRead = 20;

    public static readonly TimeSpan SettlePoll = TimeSpan.FromSeconds(1);

    public async IAsyncEnumerable<SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var pending = documentIds.Distinct().ToList();
        IPublicDocuments.CheckWaited(pending.Count, wait);
        var settling = RoundsAsync(pending, clock.GetUtcNow() + wait, ct).SelectMany(round => round)
            .SelectMany(async (DocumentId[] part, CancellationToken _) => await SettledAsync(part, pending, ct).ConfigureAwait(false));
        await foreach (var settled in settling.ConfigureAwait(false)) yield return settled;
    }

    private async IAsyncEnumerable<DocumentId[][]> RoundsAsync(List<DocumentId> pending, DateTimeOffset until,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        yield return [.. pending.Chunk(DocumentsPerRead)];
        while (pending.Count > 0 && until - clock.GetUtcNow() is { Ticks: > 0 } left)
        {
            await Task.Delay(left < SettlePoll ? left : SettlePoll, clock, ct).ConfigureAwait(false);
            yield return [.. pending.Chunk(DocumentsPerRead)];
        }
    }

    private async Task<IEnumerable<SettledDocument>> SettledAsync(DocumentId[] ids, List<DocumentId> pending, CancellationToken ct)
    {
        var found = (await store.GetAllAsync(ids, ct).ConfigureAwait(false)).ToDictionary(s => s.Record.DocumentId);
        List<SettledDocument> settled = [.. ids.Select(id => new SettledDocument(id, found.GetValueOrDefault(id)?.Record) { EventScores = found.GetValueOrDefault(id)?.EventScores })
            .Where(s => s.Record is not { Status: DocumentStatus.Pending })];
        pending.RemoveAll(id => settled.Exists(s => s.DocumentId == id));
        return settled;
    }
}
