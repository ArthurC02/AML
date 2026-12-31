using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.Persistence;
using Dapper;

namespace Aml.Tests;

public abstract class DocumentStopTestBase : IDisposable
{
    protected const string Url = "https://news.example.test/a/1";
    protected static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);
    protected static readonly DocumentId DocumentId = DocumentId.Of(Url);

    protected readonly TestDatabase _stopped = new();
    protected readonly TestDatabase _uninterrupted = new();

    public void Dispose()
    {
        _stopped.Dispose();
        _uninterrupted.Dispose();
        GC.SuppressFinalize(this);
    }

    protected static LocalDocuments Documents(TestDatabase db, TimeProvider clock) => new(new DocumentStore(db.Db),
        (u, _) => Task.FromResult(new PageFetch(u.AbsoluteUri, "text/html", "h", "標題", "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。")), clock);

    protected static async Task<string[]> StateAsync(TestDatabase db, CancellationToken ct)
    {
        await using var c = await db.Db.OpenAsync(ct);
        var documents = await c.QueryAsync<string>("SELECT document_id || '|' || status || '|' || requested_at || '|' || IFNULL(job_id, '') || '|' || transient || '|' || IFNULL(fetched_at, '') FROM document ORDER BY document_id");
        var jobs = await c.QueryAsync<string>("SELECT job_id || '|' || idempotency_key || '|' || status || '|' || payload || '|' || " +
            "attempt_count || '|' || created_at || '|' || next_attempt_at || '|' || IFNULL(case_id, '') FROM job WHERE job_type = 'FETCH_PAGE' ORDER BY job_id");
        return [.. documents, .. jobs];
    }

    protected static async Task StopBeforeAsync(TestDatabase db, string write, CancellationToken ct)
    {
        await using var c = await db.Db.OpenAsync(ct);
        await c.ExecuteAsync($"CREATE TRIGGER stop BEFORE {write} BEGIN SELECT RAISE(ABORT, 'stopped'); END;");
    }

    protected static async Task RestartAsync(TestDatabase db, CancellationToken ct)
    {
        await using var c = await db.Db.OpenAsync(ct);
        await c.ExecuteAsync("DROP TRIGGER stop");
    }
}
