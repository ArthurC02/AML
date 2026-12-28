using System.Net;
using System.Text;
using Aml.Core.PublicTextReading.Documents;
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
    protected readonly List<(DocumentId DocumentId, int Pieces, PageAssessmentStatus Status)> _assessments = [];

    protected FetchedPagesTestBase()
    {
        _documents = new DocumentStore(_db);
        _stub = WebStub.Site(u => _web.TryGetValue(u.AbsoluteUri, out var reply) ? reply : null);
        _fetcher = new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), _stub, _clock);
        Serve(Url, HttpStatusCode.OK, Article);
    }

    protected void Serve(string url, HttpStatusCode status, string html) => _web[url] = (status, "text/html", Encoding.UTF8.GetBytes(html));

    protected LocalDocuments Documents() => new(_documents, new WebPages(_fetcher).FetchAsync, _clock);

    protected LocalDocuments Assessed(IPageAssessor assessor) =>
        new(_documents, new WebPages(_fetcher).FetchAsync, _clock, pageAssessor: assessor,
            observeAssessment: page => _assessments.Add((page.DocumentId, page.PiecesAsked, page.Assessment.Status)));

    protected CaseAnalysisJob Analyses() => TestCases.AnalysisJob(_db, _caseService);

    protected JobDispatcher Worker(LocalDocuments documents, int maxAttempts = 3) =>
        new(_jobs, new BatchOptions { MaxAttempts = maxAttempts, RetryDelay = TimeSpan.Zero }, _clock, Analyses(), documents.Fetcher);

    protected async Task<int> PageJobsAsync(CancellationToken ct)
    {
        await using var c = await _db.OpenAsync(ct);
        return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE'");
    }
}

public sealed class RecordingPageAssessor(PageAssessorAnswer? answer, Action<TimeSpan>? onCall = null) : IPageAssessor
{
    public List<string> Sent { get; } = [];
    public List<TimeSpan> Limits { get; } = [];

    public string Version => "fake:0123456789ab";

    public Task<PageAssessorAnswer?> AssessAsync(string text, TimeSpan timeout, CancellationToken ct)
    {
        Sent.Add(text);
        Limits.Add(timeout);
        onCall?.Invoke(timeout);
        return Task.FromResult(answer);
    }
}
