using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.GoogleCloud;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Pages;

/// <summary>The pages as objects of one bucket (cloud-platform.md#state): pages/&lt;id&gt;.json changed only under its
/// generation; pending/&lt;id&gt;, the marker, whose generation is one piece of work of the page and names its task;
/// transient/&lt;latest request&gt;-&lt;id&gt; for the transient bound. New work is marked before the page says so, and a marker is
/// deleted only once claimed (ClaimAsync) and the page has no step left or is gone, or after a week with no page. A judgment's
/// document is a page here too, its marker's name saying that its work waits in the judgments' queue.</summary>
public sealed class CloudPageStore(GoogleApi api, CloudPageSettings settings, TimeProvider clock) : IPageStore, IPageTasks, IJudgmentPages
{
    /// <summary>How many objects one operation asks for at a time.</summary>
    public const int Parallel = 16;

    /// <summary>Each lost try means another writer's change landed, and a page has only a few to come.</summary>
    public const int Tries = 5;

    /// <summary>How long past the day a marker with no page is kept: nothing can refuse its page's write should that still come,
    /// so the marker outlives any process that could make it. As long, too, a judgment waits for its source's hours.</summary>
    public static readonly TimeSpan AbandonedAfter = TimeSpan.FromDays(6);

    private const string PendingPrefix = "pending/";
    private const string JudgmentMark = "judgment-";
    private const string TransientPrefix = "transient/";

    /// <param name="Marker">The generation of the marker of the page's latest work; kept when the work is done. 0: to be marked.</param>
    /// <param name="LastRequestedAt">A transient page's latest request, a search's of a page already read included; a kept page has none.</param>
    private sealed record PageObject(PageRecord Page, bool Transient, JobId JobId, BatchId BatchId, long Marker = 0, DateTimeOffset? FactsAt = null, DateTimeOffset? LastRequestedAt = null);

    private sealed record Held(PageObject Object, long Generation);

    private enum Swept { Nothing, Queued, Failed, Removed }

    private enum Removal { Removed, StillPending, NotDue }

    // A page's Chinese text as itself, not as escapes twice its length; the object is read by this store alone.
    private static readonly JsonSerializerOptions Json = new(AmlJson.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly ObjectBucket bucket = new(api, settings.Bucket);
    private readonly PageTaskQueue? queue = settings.Queue is null ? null : new(api, settings.Queue);

    private static string PageName(PageId id) => $"pages/{id}.json";

    private static string MarkerName(PageTaskOrder order) => PendingPrefix + (order.Judgment ? JudgmentMark : "") + order.PageId;

    private static PageTaskOrder Order(PageObject o) => new(o.Page.PageId, o.Marker, o.Page.JudgmentId is not null);

    private static string Time(DateTimeOffset at) => at.UtcDateTime.ToString("yyyyMMdd'T'HHmmssfffffff", CultureInfo.InvariantCulture);

    private static string TransientName(PageObject o) => $"{TransientPrefix}{Time(o.LastRequestedAt!.Value)}-{o.Page.PageId}";

    private static bool Pending(PageObject o) => o.Page.Status == PageStatus.Pending;

    private static bool FactsDue(PageObject o) => o is { Transient: false, FactsAt: null, Page.Status: PageStatus.Read };

    private static bool Withdrawn(PageObject o) => o.Page is { Status: PageStatus.Refused, Problem: JudgmentProblems.Withdrawn };

    private static bool Unfinished(PageObject o) => Pending(o) || FactsDue(o) || Withdrawn(o);

    private static PageUnderJob UnderJob(PageObject o) => new(o.Page, o.JobId, o.BatchId);

    private static PageReceipt Receipt(PageObject o) => new(o.Page.PageId, o.Page.Url, o.Page.Status, o.Page.RequestedAt, o.Page.Problem, o.Page.FetchedAt);

    private static StoredPage Stored(PageObject o) => new(Receipt(o), !o.Transient);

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

    private async Task<Held?> ReadAsync(PageId id, CancellationToken ct) => await bucket.ReadAsync(PageName(id), ct).ConfigureAwait(false) is { } stored
        ? new Held(JsonSerializer.Deserialize<PageObject>(stored.Content, Json) ?? throw new InvalidDataException("A page's object is empty."), stored.Generation) : null;

    // Each page let go once its part is taken, so many pages never hold their texts at once.
    private static async Task<IReadOnlyList<T>> PartsAsync<T>(IReadOnlyList<PageId> pageIds, Func<PageId, Task<Held?>> page, Func<PageObject, T> part, CancellationToken ct) where T : class =>
        [.. (await EachAsync(pageIds.Distinct(), async id => await page(id).ConfigureAwait(false) is { } held ? part(held.Object) : null, ct).ConfigureAwait(false)).OfType<T>()];

    public async Task<PageUnderJob?> GetAsync(PageId pageId, CancellationToken ct) => await ReadAsync(pageId, ct).ConfigureAwait(false) is { } held ? UnderJob(held.Object) : null;

    public Task<IReadOnlyList<PageUnderJob>> GetAllAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) => PartsAsync(pageIds, id => ReadAsync(id, ct), UnderJob, ct);

    public Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) => PartsAsync(pageIds, id => ReadAsync(id, ct), Receipt, ct);

    /// <summary>The page as <paramref name="change"/> leaves it (null: as it is), and whether this call wrote it. A change refused
    /// because another landed first is made again on the page that one left.</summary>
    private async Task<(Held? Page, bool Written)> ChangeAsync(PageId id, Func<PageObject?, PageObject?> change, CancellationToken ct)
    {
        (Held?, bool)? changed = null;
        for (var tried = 0; changed is null && tried < Tries; tried++) changed = await TryChangeAsync(id, change, ct).ConfigureAwait(false);
        return changed ?? throw new InvalidOperationException($"Page {id} was changed by others at each of {Tries} tries.");
    }

    private async Task<(Held?, bool)?> TryChangeAsync(PageId id, Func<PageObject?, PageObject?> change, CancellationToken ct)
    {
        var current = await ReadAsync(id, ct).ConfigureAwait(false);
        if (change(current?.Object) is not { } next) return (current, false);
        var started = clock.GetUtcNow();
        var marked = await MarkAsync(next, current?.Object, ct).ConfigureAwait(false);
        var written = await bucket.WriteAsync(PageName(id), JsonSerializer.SerializeToUtf8Bytes(marked, Json), current?.Generation ?? 0, ct,
            customTime: marked.LastRequestedAt).ConfigureAwait(false);
        if (written is not { } generation) return null;
        // This process stood still between the two, and the sweep's task may have spent its attempts on no page, its name taken
        // for a day: a new marker is new work under a new name.
        if (marked.Marker != next.Marker && clock.GetUtcNow() - started >= IPageTasks.StrandedAfter) marked = await MarkAsync(next, current?.Object, ct).ConfigureAwait(false);
        return (new Held(marked, generation), true);
    }

    private async Task<PageObject> MarkAsync(PageObject next, PageObject? current, CancellationToken ct)
    {
        if (next.Transient && next.LastRequestedAt != current?.LastRequestedAt)
            await bucket.WriteAsync(TransientName(next), [], over: null, ct).ConfigureAwait(false);
        return next.Marker == 0 && Unfinished(next)
            ? next with { Marker = (await bucket.WriteAsync(MarkerName(Order(next)), [], over: null, ct).ConfigureAwait(false))!.Value }
            : next;
    }

    private Task<bool> QueueTaskAsync(PageTaskOrder order, CancellationToken ct) =>
        (queue ?? throw new InvalidOperationException("GoogleCloud:Tasks:Queue is not set: this service makes no page tasks.")).CreateAsync(order, ct);

    public async Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<PageId> pageIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct)
    {
        await RemoveExpiredAsync(before, ct).ConfigureAwait(false);
        return await PartsAsync(pageIds, id => transient ? RequestAgainAsync(id, now, ct) : KeepAsync(id, ct), Stored, ct).ConfigureAwait(false);
    }

    private async Task<Held?> RequestAgainAsync(PageId id, DateTimeOffset now, CancellationToken ct) =>
        (await ChangeAsync(id, current => current is { Transient: true } && current.LastRequestedAt < now ? current with { LastRequestedAt = now } : null, ct).ConfigureAwait(false)).Page;

    private async Task<Held?> KeepAsync(PageId id, CancellationToken ct)
    {
        var (page, written) = await ChangeAsync(id, Kept, ct).ConfigureAwait(false);
        // Read while transient: its facts are new work. A page still PENDING keeps its marker, and with it its task.
        if (written && FactsDue(page!.Object)) await QueueTaskAsync(Order(page.Object), ct).ConfigureAwait(false);
        return page;
    }

    private static PageObject? Kept(PageObject? current) =>
        current is { Transient: true } ? current with { Transient = false, LastRequestedAt = null, Marker = Pending(current) ? current.Marker : 0 } : null;

    public Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct) =>
        EachAsync(pages, async p =>
        {
            var page = (await ChangeAsync(p.Page.PageId, current => Queued(current, p.Page, p.Job, transient), ct).ConfigureAwait(false)).Page!.Object;
            if (Unfinished(page)) await QueueTaskAsync(Order(page), ct).ConfigureAwait(false);
            // As given: a page queued again still holds its earlier fetch, which is no part of the answer.
            return page.Page is { Status: PageStatus.Pending } marked && marked.RequestedAt == p.Page.RequestedAt ? p.Page : Receipt(page);
        }, ct);

    private static PageObject? Queued(PageObject? current, PageReceipt page, NewJob job, bool transient) => current switch
    {
        null => new PageObject(new PageRecord(page.PageId, page.Url, PageStatus.Pending, page.RequestedAt), transient, job.JobId, job.BatchId, LastRequestedAt: transient ? page.RequestedAt : null),
        _ when current.JobId == job.JobId => transient ? null : Kept(current),
        _ => new PageObject(current.Page with { Status = PageStatus.Pending, Problem = null, RequestedAt = page.RequestedAt }, current.Transient && transient, job.JobId, job.BatchId,
            LastRequestedAt: current.Transient && transient ? page.RequestedAt : null),
    };

    public async Task<int> QueueAsync(IReadOnlyList<JudgmentRequest> judgments, DateTimeOffset changedBefore, CancellationToken ct) =>
        (await EachAsync(judgments, async judgment =>
        {
            var page = (await ChangeAsync(judgment.Page.PageId, current => Queued(current, judgment, changedBefore), ct).ConfigureAwait(false)).Page!.Object;
            if (Unfinished(page)) await QueueTaskAsync(Order(page), ct).ConfigureAwait(false);
            return Pending(page);
        }, ct).ConfigureAwait(false)).Count(pending => pending);

    // One pending, for a change since or an earlier one, is fetched as the source now has it.
    private static PageObject? Queued(PageObject? current, JudgmentRequest judgment, DateTimeOffset changedBefore)
    {
        var (id, url, status, at) = (judgment.Page.PageId, judgment.Page.Url, PageStatus.Pending, judgment.Page.RequestedAt);
        return current switch
        {
            null => new PageObject(new PageRecord(id, url, status, at, JudgmentId: judgment.Id), Transient: false, judgment.Job.JobId, judgment.Job.BatchId),
            _ when Pending(current) || (current.Page.Status != PageStatus.Failed && current.Page.FetchedAt >= changedBefore) => null,
            _ => new PageObject(current.Page with { Url = url, Status = status, Problem = null, RequestedAt = at }, Transient: false, judgment.Job.JobId, judgment.Job.BatchId),
        };
    }

    /// <summary>For judgments queued before: one with no page was withdrawn, though a stop left its marker.</summary>
    public async Task<IReadOnlyList<JudgmentStanding>> StandingAsync(IReadOnlyList<JudgmentId> judgments, CancellationToken ct)
    {
        var marked = (await bucket.ListAsync(PendingPrefix + JudgmentMark, endName: null, ct).ConfigureAwait(false)).ToDictionary(m => m.Name, m => m.CreatedAt, StringComparer.Ordinal);
        return await EachAsync(judgments, async id =>
        {
            var page = (await ReadAsync(DocumentKeys.PageOf(id), ct).ConfigureAwait(false))?.Object;
            return page is not null && marked.TryGetValue(MarkerName(Order(page)), out var since) ? new JudgmentStanding(id, JudgmentState.Waiting, since) : Standing(id, page);
        }, ct).ConfigureAwait(false);
    }

    private static JudgmentStanding Standing(JudgmentId id, PageObject? page) => page switch
    {
        null => new(id, JudgmentState.Settled, default),
        _ when Unfinished(page) => new(id, JudgmentState.Waiting, page.Page.RequestedAt),
        { Page.Status: PageStatus.Read } => new(id, JudgmentState.Settled, default),
        _ => new(id, JudgmentState.Unread, page.Page.FetchedAt!.Value),
    };

    /// <summary>Refused too when the page was removed and requested again since it was read: its job, one a day, is the same.</summary>
    public async Task<bool> SaveAsync(PageUnderJob stored, CancellationToken ct) =>
        (await ChangeAsync(stored.Page.PageId, current => Saved(current, stored), ct).ConfigureAwait(false)).Written;

    // A page FAILED has ended its work, so what it now still needs is new.
    private static PageObject? Saved(PageObject? current, PageUnderJob stored) =>
        current is null || current.JobId != stored.JobId || current.Page.RequestedAt != stored.Page.RequestedAt || current.Page.Status is PageStatus.Read or PageStatus.Refused ? null
            : current with { Page = stored.Page with { Url = current.Page.Url, FetchedAt = After(current, stored.Page.FetchedAt) }, Marker = Pending(current) ? current.Marker : 0 };

    // Whatever the two instances' clocks: the fact store tells which of a reading and a withdrawal came last by these, to the microsecond.
    private static DateTimeOffset? After(PageObject earlier, DateTimeOffset? now) =>
        earlier.Page.FetchedAt?.AddMicroseconds(1) is { } next && next > now ? next : now;

    private static PageId? IdAtEnd(string marker) => marker.Length > 64 && PageId.TryParse(marker[^64..], out var id) ? id : null;

    // The names begin with the time, so one listing gives the pages past the bound and no other, however many there are.
    // Returns how many objects are no marker, which are left as they are.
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

    private async Task<Removal> RemoveAsync(PageId id, DateTimeOffset before, CancellationToken ct)
    {
        Removal? removed = null;
        for (var tried = 0; removed is null && tried < Tries; tried++) removed = await TryRemoveAsync(id, before, ct).ConfigureAwait(false);
        return removed ?? throw new InvalidOperationException($"Page {id} was changed by others at each of {Tries} tries.");
    }

    // The page, then its own transient marker; one of an earlier request of the page is NotDue's to delete.
    private async Task<Removal?> TryRemoveAsync(PageId id, DateTimeOffset before, CancellationToken ct)
    {
        if (await ReadAsync(id, ct).ConfigureAwait(false) is not { Object: { Transient: true } page } held || page.LastRequestedAt > before) return Removal.NotDue;
        if (Pending(page)) return Removal.StillPending;
        if (!await bucket.DeleteAsync(PageName(id), held.Generation, ct).ConfigureAwait(false)) return null;
        await bucket.DeleteAsync(TransientName(page), generation: null, ct).ConfigureAwait(false);
        return Removal.Removed;
    }

    public async Task<int> QueueStrandedAsync(DateTimeOffset before, Func<PageReceipt, NewJob> job, CancellationToken ct) =>
        (await SweepAsync(before, DateTimeOffset.MinValue, DateTimeOffset.MinValue, "", ct).ConfigureAwait(false)).Queued;

    /// <summary>What the marker's work has left to do. A marker the page does not name is one whose page write never came, or
    /// came second: the page is made to name it, which refuses that write should it still come, so it marks its work anew.
    /// Only then may the marker be deleted. With no page there is nothing to refuse it by: NotWritten, to be tried again.</summary>
    public async Task<PageProgress> ClaimAsync(PageTaskOrder order, CancellationToken ct)
    {
        var page = (await ReadAsync(order.PageId, ct).ConfigureAwait(false))?.Object;
        if (page is not null && page.Marker != order.Marker) page = await NamedAsync(order, page, ct).ConfigureAwait(false);
        return page is null ? new PageProgress(PageStep.NotWritten)
            : page.Marker != order.Marker ? new PageProgress(PageStep.Superseded)
            : new PageProgress(Pending(page) ? PageStep.Fetch : FactsDue(page) ? PageStep.Facts : Withdrawn(page) ? PageStep.Withdraw : PageStep.Finish, UnderJob(page));
    }

    // Not when the marker is another by now, or the page has changed its own since it was read.
    private async Task<PageObject?> NamedAsync(PageTaskOrder order, PageObject read, CancellationToken ct) =>
        (await bucket.ReadAsync(MarkerName(order), ct).ConfigureAwait(false))?.Generation != order.Marker ? read
        : (await ChangeAsync(order.PageId, current => current?.Marker == read.Marker ? current with { Marker = order.Marker } : null, ct).ConfigureAwait(false)).Page?.Object;

    public Task FactsWrittenAsync(PageTaskOrder order, DateTimeOffset readAt, CancellationToken ct) =>
        ChangeAsync(order.PageId, current => current is not null && FactsDue(current) && current.Page.FetchedAt == readAt ? current with { FactsAt = clock.GetUtcNow() } : null, ct);

    /// <summary>Refused under its generation when the judgment was requested again since: that work begins with its own fetch.</summary>
    public async Task WithdrawAsync(PageTaskOrder order, CancellationToken ct)
    {
        if (await ReadAsync(order.PageId, ct).ConfigureAwait(false) is { } held && Withdrawn(held.Object) && held.Object.Marker == order.Marker)
            await bucket.DeleteAsync(PageName(order.PageId), held.Generation, ct).ConfigureAwait(false);
    }

    /// <summary>Nothing of an earlier fetch kept, as a dead job leaves its page. False (nothing changed) unless the page is PENDING
    /// for this work.</summary>
    public async Task<bool> FailAsync(PageTaskOrder order, string problem, CancellationToken ct) =>
        (await ChangeAsync(order.PageId, current => current is not null && Pending(current) && current.Marker == order.Marker
            ? current with { Page = new PageRecord(order.PageId, current.Page.Url, PageStatus.Failed, current.Page.RequestedAt, problem, FetchedAt: After(current, clock.GetUtcNow()), JudgmentId: current.Page.JudgmentId) }
            : null, ct).ConfigureAwait(false)).Written;

    /// <summary>For work claimed before: a page gone by now was removed at its bound, so nothing writes it for this marker any more. Deleted
    /// under its generation, so a marker written since, and with it newer work, stays.</summary>
    public async Task FinishAsync(PageTaskOrder order, CancellationToken ct)
    {
        if ((await ReadAsync(order.PageId, ct).ConfigureAwait(false))?.Object is not { } page || !Unfinished(page))
            await bucket.DeleteAsync(MarkerName(order), order.Marker, ct).ConfigureAwait(false);
    }

    /// <summary>A marker's task needs only the listing; its page is read once the marker is a day old. The transient bound is run
    /// too, so it holds where no submit comes.</summary>
    public async Task<PageSweep> SweepAsync(DateTimeOffset markedBefore, DateTimeOffset givenUpBefore, DateTimeOffset requestedBefore, string problem, CancellationToken ct)
    {
        var strays = await RemoveExpiredAsync(requestedBefore, ct).ConfigureAwait(false);
        var listed = (await bucket.ListAsync(PendingPrefix, endName: null, ct).ConfigureAwait(false)).ToLookup(m => IdAtEnd(m.Name) is not null);
        var swept = await EachAsync(listed[true].Where(m => m.CreatedAt <= markedBefore), marker =>
        {
            var order = new PageTaskOrder(IdAtEnd(marker.Name)!.Value, marker.Generation, marker.Name.StartsWith(PendingPrefix + JudgmentMark, StringComparison.Ordinal));
            return marker.CreatedAt < givenUpBefore ? GiveUpAsync(order, problem, abandoned: givenUpBefore - marker.CreatedAt > AbandonedAfter, ct) : QueueAgainAsync(order, ct);
        }, ct).ConfigureAwait(false);
        return new PageSweep(swept.Count(s => s == Swept.Queued), swept.Count(s => s == Swept.Failed), swept.Count(s => s == Swept.Removed), strays + listed[false].Count());
    }

    private async Task<Swept> QueueAgainAsync(PageTaskOrder order, CancellationToken ct) =>
        await QueueTaskAsync(order, ct).ConfigureAwait(false) ? Swept.Queued : Swept.Nothing;

    private async Task<Swept> GiveUpAsync(PageTaskOrder order, string problem, bool abandoned, CancellationToken ct)
    {
        var step = (await ClaimAsync(order, ct).ConfigureAwait(false)).Step;
        if (step == PageStep.Superseded || (step == PageStep.NotWritten && !abandoned)) return Swept.Nothing;
        if (step is PageStep.Facts or PageStep.Withdraw || (step == PageStep.Fetch && order.Judgment && !abandoned)) return await QueueAgainAsync(order, ct).ConfigureAwait(false);
        var failed = step == PageStep.Fetch && await FailAsync(order, problem, ct).ConfigureAwait(false);
        await FinishAsync(order, ct).ConfigureAwait(false);
        return failed ? Swept.Failed : step == PageStep.Fetch ? Swept.Nothing : Swept.Removed;
    }
}
