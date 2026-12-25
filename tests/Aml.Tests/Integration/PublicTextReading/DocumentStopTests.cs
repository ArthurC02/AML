using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.PublicTextReading.Documents;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(DocumentStore), typeof(DocumentReceiver))]
public sealed class DocumentStopTests : IDisposable
{
    private const string Url = "https://news.example.test/a/1";
    private static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);
    private static readonly DocumentId DocumentId = DocumentId.Of(Url);

    private readonly TestDatabase _stopped = new();
    private readonly TestDatabase _uninterrupted = new();

    public void Dispose()
    {
        _stopped.Dispose();
        _uninterrupted.Dispose();
    }

    private static LocalDocuments Documents(TestDatabase db, TimeProvider clock) => new(new DocumentStore(db.Db),
        (u, _) => Task.FromResult(new PageFetch(u.AbsoluteUri, "text/html", "h", "標題", "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。")), clock);

    private static async Task<string[]> StateAsync(TestDatabase db, CancellationToken ct)
    {
        await using var c = await db.Db.OpenAsync(ct);
        var documents = await c.QueryAsync<string>("SELECT document_id || '|' || status || '|' || requested_at || '|' || IFNULL(job_id, '') || '|' || IFNULL(batch_id, '') || '|' || transient || '|' || IFNULL(fetched_at, '') FROM document ORDER BY document_id");
        var jobs = await c.QueryAsync<string>("SELECT job_id || '|' || batch_id || '|' || idempotency_key || '|' || status || '|' || payload || '|' || priority || '|' || " +
            "attempt_count || '|' || created_at || '|' || next_attempt_at || '|' || IFNULL(case_id, '') FROM job WHERE job_type = 'FETCH_PAGE' ORDER BY job_id");
        return [.. documents, .. jobs];
    }

    private static async Task StopBeforeAsync(TestDatabase db, string write, CancellationToken ct)
    {
        await using var c = await db.Db.OpenAsync(ct);
        await c.ExecuteAsync($"CREATE TRIGGER stop BEFORE {write} BEGIN SELECT RAISE(ABORT, 'stopped'); END;");
    }

    private static async Task RestartAsync(TestDatabase db, CancellationToken ct)
    {
        await using var c = await db.Db.OpenAsync(ct);
        await c.ExecuteAsync("DROP TRIGGER stop");
    }

    [Fact]
    public async Task A_document_marked_without_its_job_is_queued_by_the_next_submit()
    {
        var ct = TestContext.Current.CancellationToken;
        var stopped = Documents(_stopped, new ManualTimeProvider(T0));
        await StopBeforeAsync(_stopped, "INSERT ON job", ct);

        await Assert.ThrowsAsync<SqliteException>(() => stopped.SubmitAsync([Url], transient: false, ct));
        var half = await StateAsync(_stopped, ct);
        await RestartAsync(_stopped, ct);
        var receipt = Assert.Single(await stopped.SubmitAsync([Url], transient: false, ct));
        var uninterrupted = Assert.Single(await Documents(_uninterrupted, new ManualTimeProvider(T0)).SubmitAsync([Url], transient: false, ct));

        Assert.Equal([$"{DocumentId}|PENDING"], half.Select(s => string.Join('|', s.Split('|')[..2])));
        Assert.Equal(await StateAsync(_uninterrupted, ct), await StateAsync(_stopped, ct));
        Assert.Equal((new DocumentReceipt(DocumentId, Url, DocumentStatus.Pending, T0), uninterrupted), (receipt, uninterrupted));
        var document = await stopped.StoredAsync(DocumentId, ct);
        Assert.Contains($"{document.JobId}|{document.BatchId}|FETCH_PAGE:{DocumentId}:2026-11-04|PENDING|", (await StateAsync(_stopped, ct))[1], StringComparison.Ordinal);

        await stopped.SubmitAsync([Url], transient: false, ct);
        Assert.Equal(await StateAsync(_uninterrupted, ct), await StateAsync(_stopped, ct));
    }

    [Fact]
    public async Task The_upkeep_leaves_a_document_with_its_job_and_a_settled_document_alone()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var documents = Documents(_stopped, clock);
        await documents.SubmitAsync(["https://news.example.test/a/2"], transient: false, ct);
        foreach (var url in new[] { Url, "https://news.example.test/a/3" })
        {
            var queued = await documents.SubmittedDocumentAsync(url, transient: true, ct);
            await documents.FetchAsync(new PageJob(queued.DocumentId, url), (await documents.StoredAsync(queued.DocumentId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
        }
        await using (var c = await _stopped.Db.OpenAsync(ct))
            await c.ExecuteAsync($"DELETE FROM job WHERE idempotency_key LIKE 'FETCH_PAGE:{DocumentId}:%'");
        var before = await StateAsync(_stopped, ct);
        clock.Advance(DocumentReceiver.MaxAge);

        Assert.Equal(0, await documents.Fetcher.QueueStrandedAsync(ct));

        Assert.Equal(before, await StateAsync(_stopped, ct));
    }

    [Theory]
    [InlineData("last_requested_at = '2026-11-05T00:00:02.0000000Z'")]
    [InlineData("transient = 0")]
    public async Task A_document_requested_again_or_kept_after_the_removal_found_it_stays_with_its_job(string meanwhile)
    {
        var ct = TestContext.Current.CancellationToken;
        const string Second = "https://news.example.test/a/2";
        var secondId = DocumentId.Of(Second).ToString();
        var clock = new ManualTimeProvider(T0);
        var documents = Documents(_stopped, clock);
        foreach (var url in new[] { Url, Second })
        {
            var queued = await documents.SubmittedDocumentAsync(url, transient: true, ct);
            await documents.FetchAsync(new PageJob(queued.DocumentId, url), (await documents.StoredAsync(queued.DocumentId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
            clock.Advance(TimeSpan.FromSeconds(1));
        }
        clock.Advance(DocumentReceiver.MaxAge);
        await using (var c = await _stopped.Db.OpenAsync(ct))
            await c.ExecuteAsync($"CREATE TRIGGER meanwhile BEFORE DELETE ON job WHEN OLD.idempotency_key LIKE 'FETCH_PAGE:{DocumentId}:%' " +
                $"BEGIN UPDATE document SET {meanwhile} WHERE document_id = '{secondId}'; END;");
        var second = (await StateAsync(_stopped, ct)).Where(s => s.Contains(secondId, StringComparison.Ordinal)).ToList();

        await documents.RunBoundAsync(ct);

        var left = await StateAsync(_stopped, ct);
        Assert.Equal(2, left.Length);
        Assert.All(left, s => Assert.Contains(secondId, s, StringComparison.Ordinal));
        Assert.Equal(second[1], left[1]);
    }

    [Fact]
    public async Task A_document_whose_jobs_went_before_it_is_removed_by_the_next_removal()
    {
        var ct = TestContext.Current.CancellationToken;
        const string Other = "https://news.example.test/a/2";
        var clocks = (Stopped: new ManualTimeProvider(T0), Uninterrupted: new ManualTimeProvider(T0));
        var (stopped, uninterrupted) = (Documents(_stopped, clocks.Stopped), Documents(_uninterrupted, clocks.Uninterrupted));
        foreach (var documents in new[] { stopped, uninterrupted })
        {
            var queued = await documents.SubmittedDocumentAsync(Url, transient: true, ct);
            await documents.FetchAsync(new PageJob(DocumentId, Url), (await documents.StoredAsync(queued.DocumentId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
        }
        clocks.Stopped.Advance(DocumentReceiver.TransientFor);
        clocks.Uninterrupted.Advance(DocumentReceiver.TransientFor);
        Task RemoveAsync(LocalDocuments documents) => documents.SubmitAsync([Other], transient: false, ct);

        await StopBeforeAsync(_stopped, "DELETE ON document", ct);
        await Assert.ThrowsAsync<SqliteException>(() => RemoveAsync(stopped));
        var half = await StateAsync(_stopped, ct);
        await RestartAsync(_stopped, ct);
        await RemoveAsync(stopped);
        await RemoveAsync(uninterrupted);

        Assert.Equal([$"{DocumentId}|READ"], half.Select(s => string.Join('|', s.Split('|')[..2])));
        var removed = await StateAsync(_uninterrupted, ct);
        Assert.Equal(2, removed.Length);
        Assert.Equal(removed, await StateAsync(_stopped, ct));
        await RemoveAsync(stopped);
        Assert.Equal(removed, await StateAsync(_stopped, ct));
        Assert.Equal(DocumentStatus.Pending, (await stopped.SubmitOneAsync(Url, transient: true, ct)).Status);
        Assert.Equal(DocumentStatus.Pending, (await uninterrupted.SubmitOneAsync(Url, transient: true, ct)).Status);
        Assert.Equal(await StateAsync(_uninterrupted, ct), await StateAsync(_stopped, ct));
    }
}
