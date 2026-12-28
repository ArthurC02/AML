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
        await foreach (var each in documents.GetAllAsync([.. documentIds.Distinct()], wait, ct).ConfigureAwait(false))
            found[each.DocumentId] = each.Record;
        return found;
    }
}

public sealed class DocumentsPendingException : Exception
{
    public DocumentsPendingException(string errorCode) : base(errorCode) { }
}

public sealed class DocumentReceiver(IDocumentStore store, TimeProvider clock) : IPublicDocuments
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);

    public static readonly TimeSpan TransientFor = TimeSpan.FromHours(2);

    public Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) => SubmitAsync(canonicalUrls, transient: false, ct);

    public Task<IReadOnlyList<DocumentReceipt>> SubmitTransientAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) => SubmitAsync(canonicalUrls, transient: true, ct);

    private async Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct)
    {
        if (canonicalUrls.Count == 0) return [];
        var now = clock.GetUtcNow();
        var documentIds = canonicalUrls.Select(DocumentId.Of).ToList();
        var urls = canonicalUrls.Zip(documentIds).DistinctBy(u => u.Second).ToList();
        var stored = await StoredAsync(urls.Select(u => u.Second), transient, now, ct).ConfigureAwait(false);
        var answers = urls.Where(u => Reused(stored.GetValueOrDefault(u.Second), now)).ToDictionary(u => u.Second, u => stored[u.Second].Document);
        foreach (var document in await QueueAsync(urls.Where(u => !answers.ContainsKey(u.Second)).Select(u => u.First), transient, now, ct).ConfigureAwait(false))
            answers[document.DocumentId] = document;
        return [.. documentIds.Select(id => answers[id])];
    }

    private async Task<Dictionary<DocumentId, StoredDocument>> StoredAsync(IEnumerable<DocumentId> documentIds, bool transient, DateTimeOffset now, CancellationToken ct) =>
        (await store.SubmittedAsync([.. documentIds], transient, new(now - TransientFor, now), ct).ConfigureAwait(false)).ToDictionary(s => s.Document.DocumentId);

    private async Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IEnumerable<string> urls, bool transient, DateTimeOffset now, CancellationToken ct)
    {
        List<(DocumentReceipt, NewJob)> fetches = [.. urls.Select(u => new DocumentReceipt(DocumentId.Of(u), u, DocumentStatus.Pending, now)).Select(receipt => (receipt, PageFetcher.Job(receipt)))];
        return fetches.Count == 0 ? [] : await store.QueueAsync(fetches, transient, ct).ConfigureAwait(false);
    }

    private static bool Reused(StoredDocument? stored, DateTimeOffset now) =>
        stored is { Document: { Status: not DocumentStatus.Pending, FetchedAt: { } at } document } && ((stored.Kept && document.Status == DocumentStatus.Read) || now - at < MaxAge);

    public async Task<DocumentRecord?> GetAsync(DocumentId documentId, CancellationToken ct) => (await GetWithJobAsync(documentId, ct).ConfigureAwait(false))?.Record;

    public Task<DocumentUnderJob?> GetWithJobAsync(DocumentId documentId, CancellationToken ct) => store.GetAsync(documentId, ct);

    public const int DocumentsPerRead = 20;

    public static readonly TimeSpan SettlePoll = TimeSpan.FromSeconds(1);

    public async IAsyncEnumerable<SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var ids = documentIds.Distinct().ToList();
        IPublicDocuments.CheckWaited(ids.Count, wait);
        var until = clock.GetUtcNow() + wait;
        var pending = new List<DocumentId>();
        await foreach (var settled in SettledAsync(ids, pending, ct).ConfigureAwait(false)) yield return settled;
        var later = MovedAsync(pending, until, ct).SelectMany(moved => SettledAsync(moved, pending, ct));
        await foreach (var settled in later.ConfigureAwait(false)) yield return settled;
    }

    private async IAsyncEnumerable<List<DocumentId>> MovedAsync(List<DocumentId> pending, DateTimeOffset until,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        while (pending.Count > 0 && clock.GetUtcNow() < until)
            yield return await MovedOnceAsync(pending, until, ct).ConfigureAwait(false);
    }

    private async Task<List<DocumentId>> MovedOnceAsync(List<DocumentId> pending, DateTimeOffset until, CancellationToken ct)
    {
        var left = until - clock.GetUtcNow();
        await Task.Delay(left < SettlePoll ? left : SettlePoll, clock, ct).ConfigureAwait(false);
        var still = (await store.GetReceiptsAsync(pending, ct).ConfigureAwait(false))
            .Where(r => r.Status == DocumentStatus.Pending).Select(r => r.DocumentId).ToHashSet();
        var moved = pending.Where(id => !still.Contains(id)).ToList();
        pending.RemoveAll(id => !still.Contains(id));
        return moved;
    }

    private IAsyncEnumerable<SettledDocument> SettledAsync(List<DocumentId> ids, List<DocumentId> pending, CancellationToken ct) =>
        ids.Chunk(DocumentsPerRead).ToAsyncEnumerable()
            .SelectMany<DocumentId[], SettledDocument>(async (chunk, _) => await ReadSettledAsync(chunk, pending, ct).ConfigureAwait(false));

    private async Task<List<SettledDocument>> ReadSettledAsync(DocumentId[] ids, List<DocumentId> pending, CancellationToken ct)
    {
        var found = (await store.GetAllAsync(ids, ct).ConfigureAwait(false)).ToDictionary(s => s.Record.DocumentId, s => s.Record);
        pending.AddRange(ids.Where(id => StillPending(found.GetValueOrDefault(id))));
        return [.. ids.Where(id => !StillPending(found.GetValueOrDefault(id))).Select(id => new SettledDocument(id, found.GetValueOrDefault(id)))];
    }

    private static bool StillPending(DocumentRecord? document) => document is { Status: DocumentStatus.Pending };
}
