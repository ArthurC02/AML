using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Services.Ports;
using Dapper;
using Microsoft.Data.Sqlite;
using static Aml.Infra.Persistence.SqliteValues;

namespace Aml.Infra.PublicTextReading.Persistence;

public sealed class DocumentStore(SqliteDatabase db) : IDocumentStore, IJobOwner
{
    private sealed record Row(string DocumentId, string CanonicalUrl, string Status, string? Problem, string RequestedAt, string? JobId, string? BatchId,
        string? FinalUrl, string? MediaType, string? Title, string? FetchedAt, string? ContentHash, string? MainText, string? ReadingJson,
        string? PublishedOn, string? PublishedOnSource);

    private sealed record ReceiptRow(string DocumentId, string CanonicalUrl, string Status, string RequestedAt, string? Problem, string? FetchedAt, long Transient);

    public const int IdsPerStatement = 500;

    public async Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct) => (await GetAllAsync([documentId], ct).ConfigureAwait(false)).SingleOrDefault();

    private static string[] Texts(IEnumerable<DocumentId> documentIds) => [.. documentIds.Select(id => id.ToString())];

    public async Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct)
    {
        if (documentIds.Count == 0) return [];
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var rows = await QueryAsync<Row>(c, null, "Document.GetDocuments", Texts(documentIds), ct).ConfigureAwait(false);
        return [.. rows.Select(row =>
        {
            var reading = row.ReadingJson is null ? null : JsonSerializer.Deserialize<DocumentReading>(row.ReadingJson, AmlJson.Options);
            return new DocumentUnderJob(new DocumentRecord(DocumentId.Parse(row.DocumentId), row.CanonicalUrl, EnumCodes.ParseCode<DocumentStatus>(row.Status), ParseTime(row.RequestedAt),
                row.Problem, row.FinalUrl, row.MediaType, row.Title, row.FetchedAt is null ? null : ParseTime(row.FetchedAt), row.ContentHash, row.MainText,
                reading?.Persons, reading?.OtherEvents, reading?.Model, PartialDate.Parse(row.PublishedOn),
                row.PublishedOnSource is null ? null : EnumCodes.ParseCode<PublicationSource>(row.PublishedOnSource), reading?.PageJudgment), row.JobId is null ? null : new JobId(row.JobId), row.BatchId is null ? null : new BatchId(row.BatchId));
        })];
    }

    private async Task<List<T>> QueryAsync<T>(SqliteConnection c, SqliteTransaction? tx, string statement, IReadOnlyList<string> documentIds, CancellationToken ct)
    {
        var rows = new List<T>();
        foreach (var chunk in documentIds.Chunk(IdsPerStatement))
            rows.AddRange(await c.QueryAsync<T>(new CommandDefinition(db.Sql[statement], new { documentIds = chunk }, tx, cancellationToken: ct)).ConfigureAwait(false));
        return rows;
    }

    public async Task<IReadOnlyList<DocumentReceipt>> GetReceiptsAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct)
    {
        if (documentIds.Count == 0) return [];
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        return [.. (await ReceiptsAsync(c, null, Texts(documentIds), ct).ConfigureAwait(false)).Select(s => s.Document)];
    }

    private async Task<IReadOnlyList<StoredDocument>> ReceiptsAsync(SqliteConnection c, SqliteTransaction? tx, IReadOnlyList<string> documentIds, CancellationToken ct) =>
        [.. (await QueryAsync<ReceiptRow>(c, tx, "Document.GetDocumentReceipts", documentIds, ct).ConfigureAwait(false)).Select(row =>
            new StoredDocument(new DocumentReceipt(DocumentId.Parse(row.DocumentId), row.CanonicalUrl, EnumCodes.ParseCode<DocumentStatus>(row.Status), ParseTime(row.RequestedAt), row.Problem,
                row.FetchedAt is null ? null : ParseTime(row.FetchedAt)), row.Transient == 0))];

    private async Task KeepAsync(SqliteConnection c, SqliteTransaction tx, IReadOnlyList<string> documentIds, CancellationToken ct)
    {
        foreach (var chunk in documentIds.Chunk(IdsPerStatement))
            await c.ExecuteAsync(new CommandDefinition(db.Sql["Document.KeepDocuments"], new { documentIds = chunk }, tx, cancellationToken: ct)).ConfigureAwait(false);
    }

    private async Task RequestAgainAsync(SqliteConnection c, SqliteTransaction tx, IReadOnlyList<string> documentIds, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var chunk in documentIds.Chunk(IdsPerStatement))
            await c.ExecuteAsync(new CommandDefinition(db.Sql["Document.RequestAgain"], new { documentIds = chunk, now = FormatTime(now) }, tx, cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct)
    {
        var expired = await ForgetJobsAsync(FormatTime(before), ct).ConfigureAwait(false);
        var ids = Texts(documentIds);
        return await db.WriteAsync(async (c, tx) =>
        {
            foreach (var chunk in expired.Chunk(IdsPerStatement))
                await c.ExecuteAsync(new CommandDefinition(db.Sql["Document.RemoveExpiredDocuments"], new { documentIds = chunk, before = FormatTime(before) }, tx, cancellationToken: ct)).ConfigureAwait(false);
            if (ids.Length == 0) return (IReadOnlyList<StoredDocument>)[];
            await (transient ? RequestAgainAsync(c, tx, ids, now, ct) : KeepAsync(c, tx, ids, ct)).ConfigureAwait(false);
            return await ReceiptsAsync(c, tx, ids, ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct)
    {
        var answered = await MarkPendingAsync(documents, transient, ct).ConfigureAwait(false);
        var jobs = documents.Where((_, i) => answered[i].Status == DocumentStatus.Pending).ToList();
        if (jobs.Count > 0) await QueueJobsAsync(jobs, ct).ConfigureAwait(false);
        return answered;
    }

    private Task<IReadOnlyList<DocumentReceipt>> MarkPendingAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct) =>
        db.WriteAsync<IReadOnlyList<DocumentReceipt>>(async (c, tx) =>
        {
            var marked = new bool[documents.Count];
            for (var i = 0; i < documents.Count; i++)
            {
                var (document, job) = documents[i];
                var args = new { documentId = document.DocumentId.ToString(), canonicalUrl = document.Url, now = FormatTime(document.RequestedAt), jobId = job.JobId.ToString(), batchId = job.BatchId.ToString(), transient };
                marked[i] = await c.ExecuteAsync(new CommandDefinition(db.Sql["Document.QueueDocument"], args, tx, cancellationToken: ct)).ConfigureAwait(false) == 1
                    || await InsertedAsync(c, tx, "Document.InsertDocument", args, ct).ConfigureAwait(false);
            }
            if (documents.Count > 0 && !transient) await KeepAsync(c, tx, Texts(documents.Select(p => p.Document.DocumentId)), ct).ConfigureAwait(false);
            var left = Texts(documents.Where((_, i) => !marked[i]).Select(p => p.Document.DocumentId));
            var stored = (left.Length == 0 ? [] : await ReceiptsAsync(c, tx, left, ct).ConfigureAwait(false)).ToDictionary(s => s.Document.DocumentId, s => s.Document);
            return [.. documents.Select((p, i) => marked[i] ? p.Document : stored.GetValueOrDefault(p.Document.DocumentId) ?? p.Document)];
        }, ct);

    private Task<int> QueueJobsAsync(List<(DocumentReceipt Document, NewJob Job)> jobs, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            foreach (var (document, job) in jobs) await QueueJobAsync(c, tx, job, document.RequestedAt, ct).ConfigureAwait(false);
            return jobs.Count;
        }, ct);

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

    private async Task<IReadOnlyList<string>> ForgetJobsAsync(string before, CancellationToken ct)
    {
        List<string> expired;
        await using (var c = await db.OpenAsync(ct).ConfigureAwait(false))
            expired = [.. await c.QueryAsync<string>(new CommandDefinition(db.Sql["Document.ExpiredTransientDocuments"], new { before }, cancellationToken: ct)).ConfigureAwait(false)];
        if (expired.Count > 0)
            await db.WriteAsync((c, tx) => c.ExecuteAsync(new CommandDefinition(db.Sql["Document.DeleteFetchJobs"],
                expired.Select(documentId => new { documentId, before }), tx, cancellationToken: ct)), ct).ConfigureAwait(false);
        return expired;
    }

    public async Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct)
    {
        List<string> ids;
        await using (var c = await db.OpenAsync(ct).ConfigureAwait(false))
            ids = [.. await c.QueryAsync<string>(new CommandDefinition(db.Sql["Document.StrandedDocuments"], new { before = FormatTime(before) }, cancellationToken: ct)).ConfigureAwait(false)];
        if (ids.Count == 0) return 0;
        var jobs = (await GetAllAsync([.. ids.Select(DocumentId.Parse)], ct).ConfigureAwait(false)).Where(s => s is { Record.Status: DocumentStatus.Pending, JobId: not null }).Select(s =>
        {
            var p = s.Record;
            var built = job(new DocumentReceipt(p.DocumentId, p.Url, DocumentStatus.Pending, p.RequestedAt));
            return (Job: built with { JobId = s.JobId!, BatchId = s.BatchId ?? built.BatchId }, p.RequestedAt);
        }).ToList();
        return await db.WriteAsync(async (c, tx) =>
        {
            var queued = 0;
            foreach (var (built, requestedAt) in jobs) queued += await QueueJobAsync(c, tx, built, requestedAt, ct).ConfigureAwait(false) ? 1 : 0;
            return queued;
        }, ct).ConfigureAwait(false);
    }

    private Task<bool> QueueJobAsync(SqliteConnection c, SqliteTransaction tx, NewJob job, DateTimeOffset requestedAt, CancellationToken ct) =>
        JobStore.TryEnqueueAsync(db, c, tx, job with { CaseId = null }, FormatTime(requestedAt), ct);

    Task IJobOwner.FailDeadLetteredAsync(SqliteConnection c, SqliteTransaction tx, CancellationToken ct) =>
        c.ExecuteAsync(new CommandDefinition(db.Sql["Document.FailDeadLettered"], null, tx, cancellationToken: ct));

    public Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct)
    {
        var document = stored.Record;
        return db.WriteAsync(async (c, tx) => await c.ExecuteAsync(new CommandDefinition(db.Sql["Document.SaveDocument"], new
        {
            documentId = document.DocumentId.ToString(),
            jobId = stored.JobId?.ToString(),
            status = EnumCodes.Code(document.Status),
            problem = document.Problem,
            finalUrl = document.FinalUrl,
            mediaType = document.MediaType,
            title = document.Title,
            fetchedAt = document.FetchedAt is { } at ? FormatTime(at) : null,
            contentHash = document.ContentHash,
            mainText = document.Text,
            publishedOn = document.PublishedOn?.ToString(),
            publishedOnSource = document.PublishedOnSource is { } source ? EnumCodes.Code(source) : null,
            readingJson = document.Persons is null ? null : JsonSerializer.Serialize(new DocumentReading(document.Persons, document.OtherEvents ?? [], document.Model, document.PageJudgment), AmlJson.Options),
        }, tx, cancellationToken: ct)).ConfigureAwait(false) == 1, ct);
    }
}
