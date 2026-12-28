using System.Net;
using System.Text;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Dapper;

namespace Aml.Tests;

public abstract class FetchedPagesTestBase : ServiceTestBase
{
    protected const string Url = "https://news.example.test/a/1";
    protected const string Article = "<html><body><article><p>被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。</p></article></body></html>";

    protected readonly DocumentStore _documents;
    protected readonly ManualTimeProvider _clock = new(T0);
    protected readonly Dictionary<string, (HttpStatusCode Status, string Type, byte[] Body)> _web = new(StringComparer.Ordinal);
    protected readonly WebStub _stub;
    protected readonly PoliteFetcher _fetcher;
    protected readonly List<(DocumentId DocumentId, int Pieces, PageJudgmentStatus Status)> _judgments = [];

    protected FetchedPagesTestBase()
    {
        _documents = new DocumentStore(_db);
        _stub = new WebStub(u => u.AbsolutePath == "/robots.txt" ? (HttpStatusCode.NotFound, "text/plain", [])
            : _web.TryGetValue(u.AbsoluteUri, out var reply) ? reply : (HttpStatusCode.NotFound, "text/html", []));
        _fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), _stub, _clock);
        Serve(Url, HttpStatusCode.OK, Article);
    }

    protected void Serve(string url, HttpStatusCode status, string html) => _web[url] = (status, "text/html", Encoding.UTF8.GetBytes(html));

    protected LocalDocuments Documents(params IStageReader[] stageReaders) =>
        new(_documents, (url, ct) => WebPages.ReadAsync(_fetcher, url, ct), _clock, stageReaders: stageReaders);

    protected LocalDocuments Judged(IPageJudge judge) =>
        new(_documents, (url, ct) => WebPages.ReadAsync(_fetcher, url, ct), _clock, pageJudge: judge,
            observeJudgment: page => _judgments.Add((page.DocumentId, page.PiecesAsked, page.Judgment.Status)));

    protected CaseAnalysisJob Analyses() => new(_caseService, new Aml.Infra.Cases.Txt.TxtCaseReader());

    protected JobDispatcher Worker(LocalDocuments documents, int maxAttempts = 3) =>
        new(_jobs, new BatchOptions { MaxAttempts = maxAttempts, RetryDelay = TimeSpan.Zero }, _clock, Analyses(), documents.Fetcher);

    protected async Task<int> PageJobsAsync(CancellationToken ct)
    {
        await using var c = await _db.OpenAsync(ct);
        return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'");
    }
}

public sealed class RecordingPageJudge(PageJudgeAnswer? answer, Action<TimeSpan>? onCall = null) : IPageJudge
{
    public List<string> Sent { get; } = [];
    public List<TimeSpan> Limits { get; } = [];

    public string Version => "fake:0123456789ab";

    public Task<PageJudgeAnswer?> JudgeAsync(string text, TimeSpan timeout, CancellationToken ct)
    {
        Sent.Add(text);
        Limits.Add(timeout);
        onCall?.Invoke(timeout);
        return Task.FromResult(answer);
    }
}

public sealed class FixedStageReader(string name, LegalStage? stage) : IStageReader
{
    public string Name => name;

    public StageAnswer? Read(string text, IReadOnlyList<string> names) => stage is { } s ? new StageAnswer(s) : null;
}
