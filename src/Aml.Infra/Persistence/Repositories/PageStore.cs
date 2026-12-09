using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Services.Ports;
using Aml.Core.Shared;
using Aml.Infra.Jobs;
using Dapper;
using Microsoft.Data.Sqlite;
using static Aml.Infra.Persistence.SqliteValues;

namespace Aml.Infra.Persistence.Repositories;

public sealed class PageStore(SqliteDatabase db) : IPageStore
{
    private sealed record Row(string PageId, string CanonicalUrl, string Status, string? Problem, string RequestedAt, string? JobId, string? BatchId,
        string? FinalUrl, string? MediaType, string? Title, string? FetchedAt, string? ContentHash, string? MainText, string? ReadingJson,
        string? PublishedOn, string? PublishedOnSource);

    private sealed record ReceiptRow(string PageId, string CanonicalUrl, string Status, string RequestedAt, string? Problem, string? FetchedAt, long Transient);

    /// <summary>The ids of one IN list: any number of ids is read in statements of this many.</summary>
    public const int IdsPerStatement = 500;

    public async Task<PageRecord?> GetAsync(string pageId, CancellationToken ct) => (await GetAllAsync([pageId], ct).ConfigureAwait(false)).SingleOrDefault();

    public async Task<IReadOnlyList<PageRecord>> GetAllAsync(IReadOnlyList<string> pageIds, CancellationToken ct)
    {
        if (pageIds.Count == 0) return [];
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var rows = await QueryAsync<Row>(c, null, "Extraction.GetPages", pageIds, ct).ConfigureAwait(false);
        return [.. rows.Select(row =>
        {
            var reading = row.ReadingJson is null ? null : JsonSerializer.Deserialize<PageReading>(row.ReadingJson, CaseJson.Options);
            return new PageRecord(row.PageId, row.CanonicalUrl, EnumCodes.ParseCode<PageStatus>(row.Status), ParseTime(row.RequestedAt), row.JobId, row.BatchId,
                row.Problem, row.FinalUrl, row.MediaType, row.Title, row.FetchedAt is null ? null : ParseTime(row.FetchedAt), row.ContentHash, row.MainText,
                reading?.Persons, reading?.OtherEvents, reading?.Model, PartialDate.Parse(row.PublishedOn),
                row.PublishedOnSource is null ? null : EnumCodes.ParseCode<PublicationSource>(row.PublishedOnSource), reading?.Judgment);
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
        [.. (await QueryAsync<ReceiptRow>(c, tx, "Extraction.GetPageReceipts", pageIds, ct).ConfigureAwait(false)).Select(row =>
            new StoredPage(new PageReceipt(row.PageId, row.CanonicalUrl, EnumCodes.ParseCode<PageStatus>(row.Status), ParseTime(row.RequestedAt), row.Problem,
                row.FetchedAt is null ? null : ParseTime(row.FetchedAt)), row.Transient == 0))];

    // Kept wins: whichever submit inserted a row, a kept one keeps it.
    private async Task KeepAsync(SqliteConnection c, SqliteTransaction tx, IReadOnlyList<string> pageIds, CancellationToken ct)
    {
        foreach (var chunk in pageIds.Chunk(IdsPerStatement))
            await c.ExecuteAsync(new CommandDefinition(db.Sql["Extraction.KeepPages"], new { pageIds = chunk }, tx, cancellationToken: ct)).ConfigureAwait(false);
    }

    // Three statements for up to IdsPerStatement pages: the one-day bound (and the bound's pages' jobs when it removed any),
    // the keep, the receipts' read.
    public Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<string> pageIds, bool transient, DateTimeOffset before, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            await DeleteAsync(c, tx, [], before, ct).ConfigureAwait(false);
            if (pageIds.Count == 0) return (IReadOnlyList<StoredPage>)[];
            if (!transient) await KeepAsync(c, tx, pageIds, ct).ConfigureAwait(false);
            return await ReceiptsAsync(c, tx, pageIds, ct).ConfigureAwait(false);
        }, ct);

    // Transactional outbox: the pages' state and their jobs commit together, or none does.
    public Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct) =>
        db.WriteAsync<IReadOnlyList<PageReceipt>>(async (c, tx) =>
        {
            var queued = new bool[pages.Count];
            for (var i = 0; i < pages.Count; i++)
            {
                var (page, job) = pages[i];
                var now = FormatTime(page.RequestedAt);
                queued[i] = await JobStore.TryEnqueueAsync(db, c, tx, job, now, ct).ConfigureAwait(false);
                if (!queued[i]) continue;
                var args = new { pageId = page.PageId, canonicalUrl = page.Url, now, jobId = job.JobId, batchId = job.BatchId, transient };
                if (await c.ExecuteAsync(new CommandDefinition(db.Sql["Extraction.QueuePage"], args, tx, cancellationToken: ct)).ConfigureAwait(false) == 0)
                    await c.ExecuteAsync(new CommandDefinition(db.Sql["Extraction.InsertPage"], args, tx, cancellationToken: ct)).ConfigureAwait(false);
            }
            if (pages.Count > 0 && !transient) await KeepAsync(c, tx, [.. pages.Select(p => p.Page.PageId)], ct).ConfigureAwait(false);
            // A page whose day's job was already queued is answered as that job has left it.
            var left = pages.Where((_, i) => !queued[i]).Select(p => p.Page.PageId).ToList();
            var stored = (left.Count == 0 ? [] : await ReceiptsAsync(c, tx, left, ct).ConfigureAwait(false)).ToDictionary(s => s.Page.PageId, s => s.Page, StringComparer.Ordinal);
            return [.. pages.Select((p, i) => queued[i] ? p.Page with { Status = PageStatus.Pending, Problem = null } : stored.GetValueOrDefault(p.Page.PageId) ?? p.Page)];
        }, ct);

    public Task ReleaseAsync(IReadOnlyList<string> pageIds, DateTimeOffset before, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            await DeleteAsync(c, tx, pageIds, before, ct).ConfigureAwait(false);
            return pageIds; // WriteAsync answers a value; nothing reads it
        }, ct);

    // The transient pages named (by the primary key) and those past the bound (through the partial index ix_web_page_transient,
    // so a store with no transient page reads no page row), with their fetch jobs (the jobs' payload holds the URL).
    private async Task DeleteAsync(SqliteConnection c, SqliteTransaction tx, IReadOnlyList<string> pageIds, DateTimeOffset before, CancellationToken ct)
    {
        var removed = pageIds.Count == 0 ? [] : (await c.QueryAsync<string>(new CommandDefinition(db.Sql["Extraction.ReleasePages"],
            new { pageIds }, tx, cancellationToken: ct)).ConfigureAwait(false)).ToList();
        removed.AddRange(await c.QueryAsync<string>(new CommandDefinition(db.Sql["Extraction.ExpireTransientPages"],
            new { before = FormatTime(before) }, tx, cancellationToken: ct)).ConfigureAwait(false));
        if (removed.Count > 0)
            await c.ExecuteAsync(new CommandDefinition(db.Sql["Extraction.DeletePageJobs"], removed.Select(pageId => new { pageId }), tx, cancellationToken: ct)).ConfigureAwait(false);
    }

    public Task<bool> SaveAsync(PageRecord page, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) => await c.ExecuteAsync(new CommandDefinition(db.Sql["Extraction.SavePage"], new
        {
            pageId = page.PageId,
            jobId = page.JobId,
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
