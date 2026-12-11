using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Services.Ports;
using Dapper;
using Microsoft.Data.Sqlite;
using static Aml.Infra.Persistence.SqliteValues;

namespace Aml.Infra.PublicTextReading.Persistence;

public sealed class PageStore(SqliteDatabase db) : IPageStore, IJobOwner
{
    private sealed record Row(string PageId, string CanonicalUrl, string Status, string? Problem, string RequestedAt, string? JobId, string? BatchId,
        string? FinalUrl, string? MediaType, string? Title, string? FetchedAt, string? ContentHash, string? MainText, string? ReadingJson,
        string? PublishedOn, string? PublishedOnSource);

    private sealed record ReceiptRow(string PageId, string CanonicalUrl, string Status, string RequestedAt, string? Problem, string? FetchedAt, long Transient);

    /// <summary>The ids of one IN list: any number of ids is read in statements of this many.</summary>
    public const int IdsPerStatement = 500;

    public async Task<PageUnderJob?> GetAsync(string pageId, CancellationToken ct) => (await GetAllAsync([pageId], ct).ConfigureAwait(false)).SingleOrDefault();

    public async Task<IReadOnlyList<PageUnderJob>> GetAllAsync(IReadOnlyList<string> pageIds, CancellationToken ct)
    {
        if (pageIds.Count == 0) return [];
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var rows = await QueryAsync<Row>(c, null, "Page.GetPages", pageIds, ct).ConfigureAwait(false);
        return [.. rows.Select(row =>
        {
            var reading = row.ReadingJson is null ? null : JsonSerializer.Deserialize<PageReading>(row.ReadingJson, CaseJson.Options);
            return new PageUnderJob(new PageRecord(row.PageId, row.CanonicalUrl, EnumCodes.ParseCode<PageStatus>(row.Status), ParseTime(row.RequestedAt),
                row.Problem, row.FinalUrl, row.MediaType, row.Title, row.FetchedAt is null ? null : ParseTime(row.FetchedAt), row.ContentHash, row.MainText,
                reading?.Persons, reading?.OtherEvents, reading?.Model, PartialDate.Parse(row.PublishedOn),
                row.PublishedOnSource is null ? null : EnumCodes.ParseCode<PublicationSource>(row.PublishedOnSource), reading?.Judgment), row.JobId, row.BatchId);
        })];
    }

    // The primary key, an IN list of at most IdsPerStatement ids a statement, so any number of ids is read.
    private async Task<List<T>> QueryAsync<T>(SqliteConnection c, SqliteTransaction? tx, string statement, IReadOnlyList<string> pageIds, CancellationToken ct)
    {
        var rows = new List<T>();
        foreach (var chunk in pageIds.Chunk(IdsPerStatement))
            rows.AddRange(await c.QueryAsync<T>(new CommandDefinition(db.Sql[statement], new { pageIds = chunk }, tx, cancellationToken: ct)).ConfigureAwait(false));
        return rows;
    }

    public async Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<string> pageIds, CancellationToken ct)
    {
        if (pageIds.Count == 0) return [];
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        return [.. (await ReceiptsAsync(c, null, pageIds, ct).ConfigureAwait(false)).Select(s => s.Page)];
    }

    private async Task<IReadOnlyList<StoredPage>> ReceiptsAsync(SqliteConnection c, SqliteTransaction? tx, IReadOnlyList<string> pageIds, CancellationToken ct) =>
        [.. (await QueryAsync<ReceiptRow>(c, tx, "Page.GetPageReceipts", pageIds, ct).ConfigureAwait(false)).Select(row =>
            new StoredPage(new PageReceipt(row.PageId, row.CanonicalUrl, EnumCodes.ParseCode<PageStatus>(row.Status), ParseTime(row.RequestedAt), row.Problem,
                row.FetchedAt is null ? null : ParseTime(row.FetchedAt)), row.Transient == 0))];

    // Kept wins: whichever submit inserted a row, a kept one keeps it.
    private async Task KeepAsync(SqliteConnection c, SqliteTransaction tx, IReadOnlyList<string> pageIds, CancellationToken ct)
    {
        foreach (var chunk in pageIds.Chunk(IdsPerStatement))
            await c.ExecuteAsync(new CommandDefinition(db.Sql["Page.KeepPages"], new { pageIds = chunk }, tx, cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<string> pageIds, bool transient, DateTimeOffset before, CancellationToken ct)
    {
        var removed = await ForgetJobsAsync([], before, ct).ConfigureAwait(false);
        return await db.WriteAsync(async (c, tx) =>
        {
            await RemoveAsync(c, tx, removed, ct).ConfigureAwait(false);
            if (pageIds.Count == 0) return (IReadOnlyList<StoredPage>)[];
            if (!transient) await KeepAsync(c, tx, pageIds, ct).ConfigureAwait(false);
            return await ReceiptsAsync(c, tx, pageIds, ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    // The pages first, then their jobs: a stop between leaves a page PENDING without its job, which QueueStrandedAsync queues.
    public async Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct)
    {
        var answered = await db.WriteAsync<IReadOnlyList<PageReceipt>>(async (c, tx) =>
        {
            var marked = new bool[pages.Count];
            for (var i = 0; i < pages.Count; i++)
            {
                var (page, job) = pages[i];
                var args = new { pageId = page.PageId, canonicalUrl = page.Url, now = FormatTime(page.RequestedAt), jobId = job.JobId, batchId = job.BatchId, transient };
                marked[i] = await c.ExecuteAsync(new CommandDefinition(db.Sql["Page.QueuePage"], args, tx, cancellationToken: ct)).ConfigureAwait(false) == 1
                    || await InsertedAsync(c, tx, "Page.InsertPage", args, ct).ConfigureAwait(false);
            }
            if (pages.Count > 0 && !transient) await KeepAsync(c, tx, [.. pages.Select(p => p.Page.PageId)], ct).ConfigureAwait(false);
            var left = pages.Where((_, i) => !marked[i]).Select(p => p.Page.PageId).ToList();
            var stored = (left.Count == 0 ? [] : await ReceiptsAsync(c, tx, left, ct).ConfigureAwait(false)).ToDictionary(s => s.Page.PageId, s => s.Page, StringComparer.Ordinal);
            return [.. pages.Select((p, i) => marked[i] ? p.Page : stored.GetValueOrDefault(p.Page.PageId) ?? p.Page)];
        }, ct).ConfigureAwait(false);
        var jobs = pages.Where((_, i) => answered[i].Status == PageStatus.Pending).ToList();
        if (jobs.Count > 0)
            await db.WriteAsync(async (c, tx) =>
            {
                foreach (var (page, job) in jobs) await QueueJobAsync(c, tx, page.PageId, job, FormatTime(page.RequestedAt), ct).ConfigureAwait(false);
                return jobs.Count;
            }, ct).ConfigureAwait(false);
        return answered;
    }

    // A plain INSERT whose key is already there reads as "already there" (only that statement is undone).
    private async Task<bool> InsertedAsync(SqliteConnection c, SqliteTransaction tx, string statement, object args, CancellationToken ct)
    {
        try
        {
            await c.ExecuteAsync(new CommandDefinition(db.Sql[statement], args, tx, cancellationToken: ct)).ConfigureAwait(false);
            return true;
        }
        catch (SqliteException e) when (e.SqliteExtendedErrorCode is SqliteDatabase.SqliteUniqueViolation or SqliteDatabase.SqlitePrimaryKeyViolation)
        {
            return false;
        }
    }

    public async Task ReleaseAsync(IReadOnlyList<string> pageIds, DateTimeOffset before, CancellationToken ct)
    {
        var removed = await ForgetJobsAsync(pageIds, before, ct).ConfigureAwait(false);
        if (removed.Count > 0)
            await db.WriteAsync(async (c, tx) => await RemoveAsync(c, tx, removed, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
    }

    // Before: null for a page released by name, else the bound, which each delete checks again.
    private sealed record Removal(string PageId, string? Before);

    // The transient pages named (by the primary key) and those past the bound (through the partial index ix_web_page_transient,
    // so a store with no transient page reads no page row), their fetch jobs deleted first (the jobs' payload holds the URL):
    // a stop before the pages go leaves pages without jobs, which the next removal takes.
    private async Task<IReadOnlyList<Removal>> ForgetJobsAsync(IReadOnlyList<string> pageIds, DateTimeOffset before, CancellationToken ct)
    {
        List<string> released, expired;
        await using (var c = await db.OpenAsync(ct).ConfigureAwait(false))
        {
            released = pageIds.Count == 0 ? [] : await QueryAsync<string>(c, null, "Page.ReleasablePages", pageIds, ct).ConfigureAwait(false);
            expired = [.. await c.QueryAsync<string>(new CommandDefinition(db.Sql["Page.ExpiredTransientPages"],
                new { before = FormatTime(before) }, cancellationToken: ct)).ConfigureAwait(false)];
        }
        var bound = FormatTime(before);
        List<Removal> removable = [.. released.Distinct(StringComparer.Ordinal).Select(id => new Removal(id, null)),
            .. expired.Except(released, StringComparer.Ordinal).Select(id => new Removal(id, bound))];
        if (removable.Count > 0)
            await db.WriteAsync((c, tx) => c.ExecuteAsync(new CommandDefinition(db.Sql["Page.DeleteFetchJobs"],
                removable.Select(r => new { pageId = r.PageId, before = r.Before }), tx, cancellationToken: ct)), ct).ConfigureAwait(false);
        return removable;
    }

    private async Task<int> RemoveAsync(SqliteConnection c, SqliteTransaction tx, IReadOnlyList<Removal> pages, CancellationToken ct)
    {
        var removed = 0;
        foreach (var group in pages.GroupBy(r => r.Before))
            foreach (var chunk in group.Select(r => r.PageId).Chunk(IdsPerStatement))
                removed += await c.ExecuteAsync(new CommandDefinition(db.Sql["Page.ReleasePages"], new { pageIds = chunk, before = group.Key }, tx, cancellationToken: ct)).ConfigureAwait(false);
        return removed;
    }

    public async Task<int> QueueStrandedAsync(DateTimeOffset before, Func<PageReceipt, NewJob> job, CancellationToken ct)
    {
        List<string> ids;
        await using (var c = await db.OpenAsync(ct).ConfigureAwait(false))
            ids = [.. await c.QueryAsync<string>(new CommandDefinition(db.Sql["Page.StrandedPages"], new { before = FormatTime(before) }, cancellationToken: ct)).ConfigureAwait(false)];
        if (ids.Count == 0) return 0;
        var jobs = (await GetAllAsync(ids, ct).ConfigureAwait(false)).Where(s => s is { Page.Status: PageStatus.Pending, JobId: not null }).Select(s =>
        {
            var p = s.Page;
            var built = job(new PageReceipt(p.PageId, p.Url, PageStatus.Pending, p.RequestedAt));
            return (p.PageId, Job: built with { JobId = s.JobId!, BatchId = s.BatchId ?? built.BatchId }, Now: FormatTime(p.RequestedAt));
        }).ToList();
        return await db.WriteAsync(async (c, tx) =>
        {
            var queued = 0;
            foreach (var (pageId, built, now) in jobs) queued += await QueueJobAsync(c, tx, pageId, built, now, ct).ConfigureAwait(false) ? 1 : 0;
            return queued;
        }, ct).ConfigureAwait(false);
    }

    // The job inserted, else, when a job under another id holds its key (a store written before job ids followed from the key),
    // the page put under that job, which, finished, would never run again: queued again in the same write. True when the job
    // was inserted or the page moved.
    private async Task<bool> QueueJobAsync(SqliteConnection c, SqliteTransaction tx, string pageId, NewJob job, string now, CancellationToken ct)
    {
        if (await JobStore.TryEnqueueAsync(db, c, tx, job with { CaseId = null }, now, ct).ConfigureAwait(false)) return true;
        var args = new { pageId, jobId = job.JobId, idempotencyKey = job.IdempotencyKey, now };
        await c.ExecuteAsync(new CommandDefinition(db.Sql["Page.RequeueFetchJob"], args, tx, cancellationToken: ct)).ConfigureAwait(false);
        return await c.ExecuteAsync(new CommandDefinition(db.Sql["Page.PageUnderKeyJob"], args, tx, cancellationToken: ct)).ConfigureAwait(false) == 1;
    }

    Task IJobOwner.FailDeadLetteredAsync(SqliteConnection c, SqliteTransaction tx, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition(db.Sql["Page.FailDeadLettered"], null, tx, cancellationToken: ct));

    public Task<bool> SaveAsync(PageUnderJob stored, CancellationToken ct)
    {
        var page = stored.Page;
        return db.WriteAsync(async (c, tx) => await c.ExecuteAsync(new CommandDefinition(db.Sql["Page.SavePage"], new
        {
            pageId = page.PageId,
            jobId = stored.JobId,
            status = EnumCodes.Code(page.Status),
            problem = page.Problem,
            finalUrl = page.FinalUrl,
            mediaType = page.MediaType,
            title = page.Title,
            fetchedAt = page.FetchedAt is { } at ? FormatTime(at) : null,
            contentHash = page.ContentHash,
            mainText = page.Text,
            publishedOn = page.PublishedOn?.ToString(),
            publishedOnSource = page.PublishedOnSource is { } source ? EnumCodes.Code(source) : null,
            readingJson = page.Persons is null ? null : JsonSerializer.Serialize(new PageReading(page.Persons, page.OtherEvents ?? [], page.Model, page.Judgment), CaseJson.Options),
        }, tx, cancellationToken: ct)).ConfigureAwait(false) == 1, ct);
    }
}
