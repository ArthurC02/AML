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

    private readonly JobQueue _queue = new(db);

    public async Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct) => (await GetAllAsync([documentId], ct).ConfigureAwait(false)).SingleOrDefault();

    private static string[] Texts(IEnumerable<DocumentId> documentIds) => [.. documentIds.Select(id => id.ToString())];

    public async Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct)
    {
        if (documentIds.Count == 0) return [];
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var rows = new List<Row>();
        foreach (var chunk in Texts(documentIds).Chunk(IdsPerStatement))
            rows.AddRange(await c.QueryAsync<Row>(new CommandDefinition(db.Sql["Document.GetDocuments"], new { documentIds = chunk }, cancellationToken: ct)).ConfigureAwait(false));
        return [.. rows.Select(row =>
        {
            var reading = row.ReadingJson is null ? null : JsonSerializer.Deserialize<DocumentReading>(row.ReadingJson, AmlJson.Options);
            return new DocumentUnderJob(new DocumentRecord(DocumentId.Parse(row.DocumentId), row.CanonicalUrl, EnumCodes.ParseCode<DocumentStatus>(row.Status), ParseTime(row.RequestedAt),
                row.Problem, row.FinalUrl, row.MediaType, row.Title, row.FetchedAt is null ? null : ParseTime(row.FetchedAt), row.ContentHash, row.MainText,
                reading?.Persons, reading?.OtherEvents, reading?.Model, PartialDate.Parse(row.PublishedOn),
                row.PublishedOnSource is null ? null : EnumCodes.ParseCode<PublicationSource>(row.PublishedOnSource), reading?.PageJudgment), row.JobId is null ? null : new JobId(row.JobId), row.BatchId is null ? null : new BatchId(row.BatchId));
        })];
    }

    private async Task<IReadOnlyList<StoredDocument>> ReceiptsAsync(SqliteTransaction tx, IReadOnlyList<string> documentIds, CancellationToken ct)
    {
        var rows = new List<ReceiptRow>();
        foreach (var chunk in documentIds.Chunk(IdsPerStatement))
            rows.AddRange(await tx.Connection!.QueryAsync<ReceiptRow>(new CommandDefinition(db.Sql["Document.GetDocumentReceipts"], new { documentIds = chunk }, tx, cancellationToken: ct)).ConfigureAwait(false));
        return [.. rows.Select(row =>
            new StoredDocument(new DocumentReceipt(DocumentId.Parse(row.DocumentId), row.CanonicalUrl, EnumCodes.ParseCode<DocumentStatus>(row.Status), ParseTime(row.RequestedAt), row.Problem,
                row.FetchedAt is null ? null : ParseTime(row.FetchedAt)), row.Transient == 0))];
    }

    private async Task KeepAsync(SqliteTransaction tx, IReadOnlyList<string> documentIds, CancellationToken ct)
    {
        foreach (var chunk in documentIds.Chunk(IdsPerStatement))
            await tx.Connection!.ExecuteAsync(new CommandDefinition(db.Sql["Document.KeepDocuments"], new { documentIds = chunk }, tx, cancellationToken: ct)).ConfigureAwait(false);
    }

    private async Task RequestAgainAsync(SqliteTransaction tx, IReadOnlyList<string> documentIds, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var chunk in documentIds.Chunk(IdsPerStatement))
            await tx.Connection!.ExecuteAsync(new CommandDefinition(db.Sql["Document.RequestAgain"], new { documentIds = chunk, now = FormatTime(now) }, tx, cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, DateTimeOffset now, CancellationToken ct)
    {
        var ids = Texts(documentIds);
        return await db.WriteAsync(async (_, tx) =>
        {
            await (transient ? RequestAgainAsync(tx, ids, now, ct) : KeepAsync(tx, ids, ct)).ConfigureAwait(false);
            return await ReceiptsAsync(tx, ids, ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public async Task<int> RemoveExpiredAsync(DateTimeOffset requestedBefore, CancellationToken ct)
    {
        var before = FormatTime(requestedBefore);
        var expired = await IdsAsync("Document.ExpiredTransientDocuments", before, ct).ConfigureAwait(false);
        foreach (var documentIds in expired.Chunk(IdsPerStatement))
        {
            await db.WriteAsync((c, tx) => c.ExecuteAsync(new CommandDefinition(db.Sql["Document.DeleteFetchJobs"],
                documentIds.Select(documentId => new { documentId, before }), tx, cancellationToken: ct)), ct).ConfigureAwait(false);
            await db.WriteAsync((c, tx) => c.ExecuteAsync(new CommandDefinition(db.Sql["Document.RemoveExpiredDocuments"],
                new { documentIds, before }, tx, cancellationToken: ct)), ct).ConfigureAwait(false);
        }
        return 0;
    }

    private async Task<List<string>> IdsAsync(string statement, string before, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        return [.. await c.QueryAsync<string>(new CommandDefinition(db.Sql[statement], new { before }, cancellationToken: ct)).ConfigureAwait(false)];
    }

    public async Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct)
    {
        var answered = await db.WriteAsync((_, tx) => MarkPendingAsync(tx, documents, transient, ct), ct).ConfigureAwait(false);
        var jobs = documents.Where((_, i) => answered[i].Status == DocumentStatus.Pending).Select(p => (p.Job, p.Document.RequestedAt)).ToList();
        if (jobs.Count > 0) await db.WriteAsync((_, tx) => QueueJobsAsync(tx, jobs, ct), ct).ConfigureAwait(false);
        return answered;
    }

    private async Task<IReadOnlyList<DocumentReceipt>> MarkPendingAsync(SqliteTransaction tx, IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient,
        CancellationToken ct)
    {
        var c = tx.Connection!;
        var marked = new bool[documents.Count];
        for (var i = 0; i < documents.Count; i++)
        {
            var (document, job) = documents[i];
            var (jobId, batchId, now) = (job.JobId.ToString(), job.BatchId.ToString(), FormatTime(document.RequestedAt));
            var args = new { documentId = document.DocumentId.ToString(), canonicalUrl = document.Url, now, jobId, batchId, transient };
            marked[i] = await c.ExecuteAsync(new CommandDefinition(db.Sql["Document.QueueDocument"], args, tx, cancellationToken: ct)).ConfigureAwait(false) == 1
                || await InsertedAsync(tx, args, ct).ConfigureAwait(false);
        }
        if (!transient) await KeepAsync(tx, Texts(documents.Select(p => p.Document.DocumentId)), ct).ConfigureAwait(false);
        var left = Texts(documents.Where((_, i) => !marked[i]).Select(p => p.Document.DocumentId));
        var stored = (await ReceiptsAsync(tx, left, ct).ConfigureAwait(false)).ToDictionary(s => s.Document.DocumentId, s => s.Document);
        return [.. documents.Select((p, i) => marked[i] ? p.Document : stored.GetValueOrDefault(p.Document.DocumentId) ?? p.Document)];
    }

    private async Task<int> QueueJobsAsync(SqliteTransaction tx, List<(NewJob Job, DateTimeOffset RequestedAt)> jobs, CancellationToken ct)
    {
        var queued = 0;
        foreach (var (job, requestedAt) in jobs)
            queued += await _queue.TryEnqueueAsync(tx, job with { CaseId = null }, FormatTime(requestedAt), ct).ConfigureAwait(false) ? 1 : 0;
        return queued;
    }

    private async Task<bool> InsertedAsync(SqliteTransaction tx, object args, CancellationToken ct)
    {
        try
        {
            await tx.Connection!.ExecuteAsync(new CommandDefinition(db.Sql["Document.InsertDocument"], args, tx, cancellationToken: ct)).ConfigureAwait(false);
            return true;
        }
        catch (SqliteException e) when (SqliteDatabase.IsDuplicate(e))
        {
            return false;
        }
    }

    public async Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct)
    {
        var ids = await IdsAsync("Document.StrandedDocuments", FormatTime(before), ct).ConfigureAwait(false);
        if (ids.Count == 0) return 0;
        var jobs = (await GetAllAsync([.. ids.Select(DocumentId.Parse)], ct).ConfigureAwait(false)).Where(s => s is { Record.Status: DocumentStatus.Pending, JobId: not null }).Select(s =>
        {
            var p = s.Record;
            var built = job(new DocumentReceipt(p.DocumentId, p.Url, DocumentStatus.Pending, p.RequestedAt));
            return (Job: built with { JobId = s.JobId!, BatchId = s.BatchId ?? built.BatchId }, p.RequestedAt);
        }).ToList();
        return await db.WriteAsync((_, tx) => QueueJobsAsync(tx, jobs, ct), ct).ConfigureAwait(false);
    }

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
