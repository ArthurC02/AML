using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Services.Ports;
using Microsoft.Data.Sqlite;
using static Aml.Infra.Persistence.SqliteValues;

namespace Aml.Infra.PublicTextReading.Persistence;

public sealed class DocumentStore(SqliteDatabase db) : IDocumentStore, IJobOwner
{
    private sealed record Row(string DocumentId, string CanonicalUrl, string Status, string? Problem, string RequestedAt, string? JobId,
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
        var rows = new List<Row>();
        foreach (var chunk in Texts(documentIds).Chunk(IdsPerStatement))
            rows.AddRange(await db.AllAsync<Row>("Document.GetDocuments", new { documentIds = chunk }, ct).ConfigureAwait(false));
        return [.. rows.Select(row =>
        {
            var reading = row.ReadingJson is null ? null : JsonSerializer.Deserialize<DocumentReading>(row.ReadingJson, AmlJson.Options);
            return new DocumentUnderJob(new DocumentRecord(DocumentId.Parse(row.DocumentId), row.CanonicalUrl, EnumCodes.ParseCode<DocumentStatus>(row.Status), ParseTime(row.RequestedAt),
                row.Problem, row.FinalUrl, row.MediaType, row.Title, row.FetchedAt is null ? null : ParseTime(row.FetchedAt), row.ContentHash, row.MainText,
                reading?.Persons, reading?.OtherEvents, reading?.Model, PartialDate.Parse(row.PublishedOn),
                row.PublishedOnSource is null ? null : EnumCodes.ParseCode<PublicationSource>(row.PublishedOnSource), reading?.PageAssessment), row.JobId is null ? null : new JobId(row.JobId), reading?.EventScores);
        })];
    }

    private async Task<IReadOnlyList<StoredDocument>> ReceiptsAsync(SqliteTransaction tx, IReadOnlyList<string> documentIds, CancellationToken ct)
    {
        var rows = new List<ReceiptRow>();
        foreach (var chunk in documentIds.Chunk(IdsPerStatement))
            rows.AddRange(await tx.AllAsync<ReceiptRow>(db.Sql["Document.GetDocumentReceipts"], new { documentIds = chunk }, ct).ConfigureAwait(false));
        return [.. rows.Select(row =>
            new StoredDocument(new DocumentReceipt(DocumentId.Parse(row.DocumentId), row.CanonicalUrl, EnumCodes.ParseCode<DocumentStatus>(row.Status), ParseTime(row.RequestedAt), row.Problem,
                row.FetchedAt is null ? null : ParseTime(row.FetchedAt)), row.Transient == 0))];
    }

    private async Task KeepAsync(SqliteTransaction tx, IReadOnlyList<string> documentIds, CancellationToken ct)
    {
        foreach (var chunk in documentIds.Chunk(IdsPerStatement))
            await tx.ExecuteAsync(db.Sql["Document.KeepDocuments"], new { documentIds = chunk }, ct).ConfigureAwait(false);
    }

    private async Task RequestAgainAsync(SqliteTransaction tx, IReadOnlyList<string> documentIds, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var chunk in documentIds.Chunk(IdsPerStatement))
            await tx.ExecuteAsync(db.Sql["Document.RequestAgain"], new { documentIds = chunk, now = FormatTime(now) }, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, DateTimeOffset now, CancellationToken ct)
    {
        var ids = Texts(documentIds);
        return await db.WriteAsync(async tx =>
        {
            await (transient ? RequestAgainAsync(tx, ids, now, ct) : KeepAsync(tx, ids, ct)).ConfigureAwait(false);
            return await ReceiptsAsync(tx, ids, ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public async Task<int> RemoveExpiredAsync(DateTimeOffset requestedBefore, CancellationToken ct)
    {
        var before = FormatTime(requestedBefore);
        var documentIds = await db.AllAsync<string>("Document.ExpiredTransientDocuments", new { before, limit = IdsPerStatement }, ct).ConfigureAwait(false);
        if (documentIds.Count == 0) return 0;
        await db.ChangeAsync("Document.DeleteFetchJobs", documentIds.Select(documentId => new { documentId, before }), ct).ConfigureAwait(false);
        await db.ChangeAsync("Document.RemoveExpiredDocuments", new { documentIds, before }, ct).ConfigureAwait(false);
        return 0;
    }

    public async Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct)
    {
        var answered = await db.WriteAsync(tx => MarkPendingAsync(tx, documents, transient, ct), ct).ConfigureAwait(false);
        var jobs = documents.Where((_, i) => answered[i].Status == DocumentStatus.Pending).Select(p => (p.Job, p.Document.RequestedAt)).ToList();
        if (jobs.Count > 0) await db.WriteAsync(tx => QueueJobsAsync(tx, jobs, ct), ct).ConfigureAwait(false);
        return answered;
    }

    private async Task<IReadOnlyList<DocumentReceipt>> MarkPendingAsync(SqliteTransaction tx, IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient,
        CancellationToken ct)
    {
        var marked = new bool[documents.Count];
        for (var i = 0; i < documents.Count; i++)
        {
            var (document, job) = documents[i];
            var args = new { documentId = document.DocumentId.ToString(), canonicalUrl = document.Url, now = FormatTime(document.RequestedAt), jobId = job.JobId.ToString(), transient };
            marked[i] = await tx.ExecuteAsync(db.Sql["Document.QueueDocument"], args, ct).ConfigureAwait(false) == 1
                || await tx.InsertsAsync(db.Sql["Document.InsertDocument"], args, ct).ConfigureAwait(false);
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
            queued += await _queue.TryEnqueueAsync(tx, job, FormatTime(requestedAt), ct).ConfigureAwait(false) ? 1 : 0;
        return queued;
    }

    public async Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct)
    {
        var ids = await db.AllAsync<string>("Document.StrandedDocuments", new { before = FormatTime(before), limit = IdsPerStatement }, ct).ConfigureAwait(false);
        if (ids.Count == 0) return 0;
        var jobs = (await GetAllAsync([.. ids.Select(DocumentId.Parse)], ct).ConfigureAwait(false)).Where(s => s is { Record.Status: DocumentStatus.Pending, JobId: not null }).Select(s =>
        {
            var p = s.Record;
            return (Job: job(new DocumentReceipt(p.DocumentId, p.Url, DocumentStatus.Pending, p.RequestedAt)) with { JobId = s.JobId! }, p.RequestedAt);
        }).ToList();
        return await db.WriteAsync(tx => QueueJobsAsync(tx, jobs, ct), ct).ConfigureAwait(false);
    }

    Task IJobOwner.FailDeadLetteredAsync(SqliteTransaction tx, CancellationToken ct) =>
        tx.ExecuteAsync(db.Sql["Document.FailDeadLettered"], null, ct);

    public async Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct)
    {
        var document = stored.Record;
        return await db.ChangeAsync("Document.SaveDocument", new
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
            readingJson = document.Persons is null ? null
                : JsonSerializer.Serialize(new DocumentReading(document.Persons, document.OtherEvents ?? [], document.Model, document.PageAssessment, stored.EventScores), AmlJson.Options),
        }, ct).ConfigureAwait(false) == 1;
    }
}
