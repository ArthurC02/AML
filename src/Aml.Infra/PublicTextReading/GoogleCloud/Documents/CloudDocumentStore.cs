using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.GoogleCloud;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Documents;

public sealed class CloudDocumentStore(GoogleApi api, CloudDocumentSettings settings, TimeProvider clock) : IDocumentStore, IDocumentTasks, IJudgmentDocuments
{
    public const int Parallel = 16;

    public const int Tries = 5;

    public static readonly TimeSpan AbandonedAfter = TimeSpan.FromDays(6);

    private const string PendingPrefix = "pending/";
    private const string JudgmentMark = "judgment-";
    private const string TransientPrefix = "transient/";

    private sealed record DocumentObject(DocumentRecord Record, bool Transient, JobId JobId, BatchId BatchId, long Marker = 0, DateTimeOffset? FactsAt = null, DateTimeOffset? LastRequestedAt = null);

    private sealed record Held(DocumentObject Object, long Generation);

    private enum Swept { Nothing, Queued, Failed, Removed }

    private enum Removal { Removed, StillPending, NotDue }

    private static readonly JsonSerializerOptions Json = new(AmlJson.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly ObjectBucket bucket = new(api, settings.Bucket);
    private readonly DocumentTaskQueue? queue = settings.Queue is null ? null : new(api, settings.Queue);

    private static string DocumentName(DocumentId id) => $"documents/{id}.json";

    private static string MarkerName(DocumentTaskOrder order) => PendingPrefix + (order.Judgment ? JudgmentMark : "") + order.DocumentId;

    private static DocumentTaskOrder Order(DocumentObject o) => new(o.Record.DocumentId, o.Marker, o.Record.JudgmentId is not null);

    private static string Time(DateTimeOffset at) => at.UtcDateTime.ToString("yyyyMMdd'T'HHmmssfffffff", CultureInfo.InvariantCulture);

    private static string TransientName(DocumentObject o) => $"{TransientPrefix}{Time(o.LastRequestedAt!.Value)}-{o.Record.DocumentId}";

    private static bool Pending(DocumentObject o) => o.Record.Status == DocumentStatus.Pending;

    private static bool FactsDue(DocumentObject o) => o is { Transient: false, FactsAt: null, Record.Status: DocumentStatus.Read };

    private static bool Withdrawn(DocumentObject o) => o.Record is { Status: DocumentStatus.Refused, Problem: JudgmentProblems.Withdrawn };

    private static bool Unfinished(DocumentObject o) => Pending(o) || FactsDue(o) || Withdrawn(o);

    private static DocumentUnderJob UnderJob(DocumentObject o) => new(o.Record, o.JobId, o.BatchId);

    private static DocumentReceipt Receipt(DocumentObject o) => new(o.Record.DocumentId, o.Record.Url, o.Record.Status, o.Record.RequestedAt, o.Record.Problem, o.Record.FetchedAt);

    private static StoredDocument Stored(DocumentObject o) => new(Receipt(o), !o.Transient);

    private static async Task<IReadOnlyList<TResult>> EachAsync<T, TResult>(IEnumerable<T> items, Func<T, Task<TResult>> one, CancellationToken ct)
    {
        using var slots = new SemaphoreSlim(Parallel, Parallel);
        return await Task.WhenAll(items.Select(async item =>
        {
            await slots.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                return await one(item).ConfigureAwait(false);
            }
            finally
            {
                slots.Release();
            }
        })).ConfigureAwait(false);
    }

    private async Task<Held?> ReadAsync(DocumentId id, CancellationToken ct) => await bucket.ReadAsync(DocumentName(id), ct).ConfigureAwait(false) is { } stored
        ? new Held(JsonSerializer.Deserialize<DocumentObject>(stored.Content, Json) ?? throw new InvalidDataException("A page's object is empty."), stored.Generation) : null;

    private static async Task<IReadOnlyList<T>> PartsAsync<T>(IReadOnlyList<DocumentId> documentIds, Func<DocumentId, Task<Held?>> document, Func<DocumentObject, T> part, CancellationToken ct) where T : class =>
        [.. (await EachAsync(documentIds.Distinct(), async id => await document(id).ConfigureAwait(false) is { } held ? part(held.Object) : null, ct).ConfigureAwait(false)).OfType<T>()];

    public async Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct) => await ReadAsync(documentId, ct).ConfigureAwait(false) is { } held ? UnderJob(held.Object) : null;

    public Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct) => PartsAsync(documentIds, id => ReadAsync(id, ct), UnderJob, ct);

    public Task<IReadOnlyList<DocumentReceipt>> GetReceiptsAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct) => PartsAsync(documentIds, id => ReadAsync(id, ct), Receipt, ct);

    private async Task<(Held? Document, bool Written)> ChangeAsync(DocumentId id, Func<DocumentObject?, DocumentObject?> change, CancellationToken ct)
    {
        (Held?, bool)? changed = null;
        for (var tried = 0; changed is null && tried < Tries; tried++) changed = await TryChangeAsync(id, change, ct).ConfigureAwait(false);
        return changed ?? throw new InvalidOperationException($"Page {id} was changed by others at each of {Tries} tries.");
    }

    private async Task<(Held?, bool)?> TryChangeAsync(DocumentId id, Func<DocumentObject?, DocumentObject?> change, CancellationToken ct)
    {
        var current = await ReadAsync(id, ct).ConfigureAwait(false);
        if (change(current?.Object) is not { } next) return (current, false);
        var started = clock.GetUtcNow();
        var marked = await MarkAsync(next, current?.Object, ct).ConfigureAwait(false);
        var written = await bucket.WriteAsync(DocumentName(id), JsonSerializer.SerializeToUtf8Bytes(marked, Json), current?.Generation ?? 0, ct,
            customTime: marked.LastRequestedAt).ConfigureAwait(false);
        if (written is not { } generation) return null;
        if (marked.Marker != next.Marker && clock.GetUtcNow() - started >= IDocumentTasks.StrandedAfter) marked = await MarkAsync(next, current?.Object, ct).ConfigureAwait(false);
        return (new Held(marked, generation), true);
    }

    private async Task<DocumentObject> MarkAsync(DocumentObject next, DocumentObject? current, CancellationToken ct)
    {
        if (next.Transient && next.LastRequestedAt != current?.LastRequestedAt)
            await bucket.WriteAsync(TransientName(next), [], over: null, ct).ConfigureAwait(false);
        return next.Marker == 0 && Unfinished(next)
            ? next with { Marker = (await bucket.WriteAsync(MarkerName(Order(next)), [], over: null, ct).ConfigureAwait(false))!.Value }
            : next;
    }

    private Task<bool> QueueTaskAsync(DocumentTaskOrder order, CancellationToken ct) =>
        (queue ?? throw new InvalidOperationException("GoogleCloud:Tasks:Queue is not set: this service makes no document tasks.")).CreateAsync(order, ct);

    public async Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct)
    {
        await RemoveExpiredAsync(before, ct).ConfigureAwait(false);
        return await PartsAsync(documentIds, id => transient ? RequestAgainAsync(id, now, ct) : KeepAsync(id, ct), Stored, ct).ConfigureAwait(false);
    }

    private async Task<Held?> RequestAgainAsync(DocumentId id, DateTimeOffset now, CancellationToken ct) =>
        (await ChangeAsync(id, current => current is { Transient: true } && current.LastRequestedAt < now ? current with { LastRequestedAt = now } : null, ct).ConfigureAwait(false)).Document;

    private async Task<Held?> KeepAsync(DocumentId id, CancellationToken ct)
    {
        var (document, written) = await ChangeAsync(id, Kept, ct).ConfigureAwait(false);
        if (written && FactsDue(document!.Object)) await QueueTaskAsync(Order(document.Object), ct).ConfigureAwait(false);
        return document;
    }

    private static DocumentObject? Kept(DocumentObject? current) =>
        current is { Transient: true } ? current with { Transient = false, LastRequestedAt = null, Marker = Pending(current) ? current.Marker : 0 } : null;

    public Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct) =>
        EachAsync(documents, async p =>
        {
            var document = (await ChangeAsync(p.Document.DocumentId, current => Queued(current, p.Document, p.Job, transient), ct).ConfigureAwait(false)).Document!.Object;
            if (Unfinished(document)) await QueueTaskAsync(Order(document), ct).ConfigureAwait(false);
            return document.Record is { Status: DocumentStatus.Pending } marked && marked.RequestedAt == p.Document.RequestedAt ? p.Document : Receipt(document);
        }, ct);

    private static DocumentObject? Queued(DocumentObject? current, DocumentReceipt document, NewJob job, bool transient) => current switch
    {
        null => new DocumentObject(new DocumentRecord(document.DocumentId, document.Url, DocumentStatus.Pending, document.RequestedAt), transient, job.JobId, job.BatchId, LastRequestedAt: transient ? document.RequestedAt : null),
        _ when current.JobId == job.JobId => transient ? null : Kept(current),
        _ => new DocumentObject(current.Record with { Status = DocumentStatus.Pending, Problem = null, RequestedAt = document.RequestedAt }, current.Transient && transient, job.JobId, job.BatchId,
            LastRequestedAt: current.Transient && transient ? document.RequestedAt : null),
    };

    public async Task<int> QueueAsync(IReadOnlyList<JudgmentRequest> judgments, DateTimeOffset changedBefore, CancellationToken ct) =>
        (await EachAsync(judgments, async judgment =>
        {
            var document = (await ChangeAsync(judgment.Document.DocumentId, current => Queued(current, judgment, changedBefore), ct).ConfigureAwait(false)).Document!.Object;
            if (Unfinished(document)) await QueueTaskAsync(Order(document), ct).ConfigureAwait(false);
            return Pending(document);
        }, ct).ConfigureAwait(false)).Count(pending => pending);

    private static DocumentObject? Queued(DocumentObject? current, JudgmentRequest judgment, DateTimeOffset changedBefore)
    {
        var (id, url, status, at) = (judgment.Document.DocumentId, judgment.Document.Url, DocumentStatus.Pending, judgment.Document.RequestedAt);
        return current switch
        {
            null => new DocumentObject(new DocumentRecord(id, url, status, at, JudgmentId: judgment.Id), Transient: false, judgment.Job.JobId, judgment.Job.BatchId),
            _ when Pending(current) || (current.Record.Status != DocumentStatus.Failed && current.Record.FetchedAt >= changedBefore) => null,
            _ => new DocumentObject(current.Record with { Url = url, Status = status, Problem = null, RequestedAt = at }, Transient: false, judgment.Job.JobId, judgment.Job.BatchId),
        };
    }

    public async Task<IReadOnlyList<JudgmentStanding>> StandingAsync(IReadOnlyList<JudgmentId> judgments, CancellationToken ct)
    {
        var marked = (await bucket.ListAsync(PendingPrefix + JudgmentMark, endName: null, ct).ConfigureAwait(false)).ToDictionary(m => m.Name, m => m.CreatedAt, StringComparer.Ordinal);
        return await EachAsync(judgments, async id =>
        {
            var document = (await ReadAsync(DocumentKeys.IdOf(id), ct).ConfigureAwait(false))?.Object;
            return document is not null && marked.TryGetValue(MarkerName(Order(document)), out var since) ? new JudgmentStanding(id, JudgmentState.Waiting, since) : Standing(id, document);
        }, ct).ConfigureAwait(false);
    }

    private static JudgmentStanding Standing(JudgmentId id, DocumentObject? document) => document switch
    {
        null => new(id, JudgmentState.Settled, default),
        _ when Unfinished(document) => new(id, JudgmentState.Waiting, document.Record.RequestedAt),
        { Record.Status: DocumentStatus.Read } => new(id, JudgmentState.Settled, default),
        _ => new(id, JudgmentState.Unread, document.Record.FetchedAt!.Value),
    };

    public async Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct) =>
        (await ChangeAsync(stored.Record.DocumentId, current => Saved(current, stored), ct).ConfigureAwait(false)).Written;

    private static DocumentObject? Saved(DocumentObject? current, DocumentUnderJob stored) =>
        current is null || current.JobId != stored.JobId || current.Record.RequestedAt != stored.Record.RequestedAt || current.Record.Status is DocumentStatus.Read or DocumentStatus.Refused ? null
            : current with { Record = stored.Record with { Url = current.Record.Url, FetchedAt = After(current, stored.Record.FetchedAt) }, Marker = Pending(current) ? current.Marker : 0 };

    private static DateTimeOffset? After(DocumentObject earlier, DateTimeOffset? now) =>
        earlier.Record.FetchedAt?.AddMicroseconds(1) is { } next && next > now ? next : now;

    private static DocumentId? IdAtEnd(string marker) => marker.Length > 64 && DocumentId.TryParse(marker[^64..], out var id) ? id : null;

    private async Task<int> RemoveExpiredAsync(DateTimeOffset before, CancellationToken ct)
    {
        var expired = await bucket.ListAsync(TransientPrefix, $"{TransientPrefix}{Time(before)}~", ct).ConfigureAwait(false);
        return (await EachAsync(expired, marker => RemoveExpiredAsync(marker, before, ct), ct).ConfigureAwait(false)).Count(known => !known);
    }

    private async Task<bool> RemoveExpiredAsync(ListedObject marker, DateTimeOffset before, CancellationToken ct)
    {
        if (IdAtEnd(marker.Name) is not { } id) return false;
        if (await RemoveAsync(id, before, ct).ConfigureAwait(false) == Removal.NotDue) await bucket.DeleteAsync(marker.Name, marker.Generation, ct).ConfigureAwait(false);
        return true;
    }

    private async Task<Removal> RemoveAsync(DocumentId id, DateTimeOffset before, CancellationToken ct)
    {
        Removal? removed = null;
        for (var tried = 0; removed is null && tried < Tries; tried++) removed = await TryRemoveAsync(id, before, ct).ConfigureAwait(false);
        return removed ?? throw new InvalidOperationException($"Page {id} was changed by others at each of {Tries} tries.");
    }

    private async Task<Removal?> TryRemoveAsync(DocumentId id, DateTimeOffset before, CancellationToken ct)
    {
        if (await ReadAsync(id, ct).ConfigureAwait(false) is not { Object: { Transient: true } document } held || document.LastRequestedAt > before) return Removal.NotDue;
        if (Pending(document)) return Removal.StillPending;
        if (!await bucket.DeleteAsync(DocumentName(id), held.Generation, ct).ConfigureAwait(false)) return null;
        await bucket.DeleteAsync(TransientName(document), generation: null, ct).ConfigureAwait(false);
        return Removal.Removed;
    }

    public async Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct) =>
        (await SweepAsync(before, DateTimeOffset.MinValue, DateTimeOffset.MinValue, "", ct).ConfigureAwait(false)).Queued;

    public async Task<DocumentProgress> ClaimAsync(DocumentTaskOrder order, CancellationToken ct)
    {
        var document = (await ReadAsync(order.DocumentId, ct).ConfigureAwait(false))?.Object;
        if (document is not null && document.Marker != order.Marker) document = await NamedAsync(order, document, ct).ConfigureAwait(false);
        return document is null ? new DocumentProgress(DocumentStep.NotWritten)
            : document.Marker != order.Marker ? new DocumentProgress(DocumentStep.Superseded)
            : new DocumentProgress(Pending(document) ? DocumentStep.Fetch : FactsDue(document) ? DocumentStep.Facts : Withdrawn(document) ? DocumentStep.Withdraw : DocumentStep.Finish, UnderJob(document));
    }

    private async Task<DocumentObject?> NamedAsync(DocumentTaskOrder order, DocumentObject read, CancellationToken ct) =>
        (await bucket.ReadAsync(MarkerName(order), ct).ConfigureAwait(false))?.Generation != order.Marker ? read
        : (await ChangeAsync(order.DocumentId, current => current?.Marker == read.Marker ? current with { Marker = order.Marker } : null, ct).ConfigureAwait(false)).Document?.Object;

    public Task FactsWrittenAsync(DocumentTaskOrder order, DateTimeOffset readAt, CancellationToken ct) =>
        ChangeAsync(order.DocumentId, current => current is not null && FactsDue(current) && current.Record.FetchedAt == readAt ? current with { FactsAt = clock.GetUtcNow() } : null, ct);

    public async Task WithdrawAsync(DocumentTaskOrder order, CancellationToken ct)
    {
        if (await ReadAsync(order.DocumentId, ct).ConfigureAwait(false) is { } held && Withdrawn(held.Object) && held.Object.Marker == order.Marker)
            await bucket.DeleteAsync(DocumentName(order.DocumentId), held.Generation, ct).ConfigureAwait(false);
    }

    public async Task<bool> FailAsync(DocumentTaskOrder order, string problem, CancellationToken ct) =>
        (await ChangeAsync(order.DocumentId, current => current is not null && Pending(current) && current.Marker == order.Marker
            ? current with { Record = new DocumentRecord(order.DocumentId, current.Record.Url, DocumentStatus.Failed, current.Record.RequestedAt, problem, FetchedAt: After(current, clock.GetUtcNow()), JudgmentId: current.Record.JudgmentId) }
            : null, ct).ConfigureAwait(false)).Written;

    public async Task FinishAsync(DocumentTaskOrder order, CancellationToken ct)
    {
        if ((await ReadAsync(order.DocumentId, ct).ConfigureAwait(false))?.Object is not { } document || !Unfinished(document))
            await bucket.DeleteAsync(MarkerName(order), order.Marker, ct).ConfigureAwait(false);
    }

    public async Task<DocumentSweep> SweepAsync(DateTimeOffset markedBefore, DateTimeOffset givenUpBefore, DateTimeOffset requestedBefore, string problem, CancellationToken ct)
    {
        var strays = await RemoveExpiredAsync(requestedBefore, ct).ConfigureAwait(false);
        var listed = (await bucket.ListAsync(PendingPrefix, endName: null, ct).ConfigureAwait(false)).ToLookup(m => IdAtEnd(m.Name) is not null);
        var swept = await EachAsync(listed[true].Where(m => m.CreatedAt <= markedBefore), marker =>
        {
            var order = new DocumentTaskOrder(IdAtEnd(marker.Name)!.Value, marker.Generation, marker.Name.StartsWith(PendingPrefix + JudgmentMark, StringComparison.Ordinal));
            return marker.CreatedAt < givenUpBefore ? GiveUpAsync(order, problem, abandoned: givenUpBefore - marker.CreatedAt > AbandonedAfter, ct) : QueueAgainAsync(order, ct);
        }, ct).ConfigureAwait(false);
        return new DocumentSweep(swept.Count(s => s == Swept.Queued), swept.Count(s => s == Swept.Failed), swept.Count(s => s == Swept.Removed), strays + listed[false].Count());
    }

    private async Task<Swept> QueueAgainAsync(DocumentTaskOrder order, CancellationToken ct) =>
        await QueueTaskAsync(order, ct).ConfigureAwait(false) ? Swept.Queued : Swept.Nothing;

    private async Task<Swept> GiveUpAsync(DocumentTaskOrder order, string problem, bool abandoned, CancellationToken ct)
    {
        var step = (await ClaimAsync(order, ct).ConfigureAwait(false)).Step;
        if (step == DocumentStep.Superseded || (step == DocumentStep.NotWritten && !abandoned)) return Swept.Nothing;
        if (step is DocumentStep.Facts or DocumentStep.Withdraw || (step == DocumentStep.Fetch && order.Judgment && !abandoned)) return await QueueAgainAsync(order, ct).ConfigureAwait(false);
        var failed = step == DocumentStep.Fetch && await FailAsync(order, problem, ct).ConfigureAwait(false);
        await FinishAsync(order, ct).ConfigureAwait(false);
        return failed ? Swept.Failed : step == DocumentStep.Fetch ? Swept.Nothing : Swept.Removed;
    }
}
