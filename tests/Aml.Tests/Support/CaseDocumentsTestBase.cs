using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Infra.Persistence;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests;

public abstract class CaseDocumentsTestBase : ServiceTestBase
{
    protected const string Name = "張文華", Host = "news.example.test";

    protected const string Pinned = "READ PINNED", Pending = "PENDING ";

    protected readonly ManualTimeProvider _clock;
    protected readonly Dictionary<string, PageFetch> _web = new(StringComparer.Ordinal);
    protected readonly LocalDocuments _documents;
    protected readonly CaseDocumentsService _service;

    protected CaseDocumentsTestBase() : this(new ManualTimeProvider(T0)) { }

    private CaseDocumentsTestBase(ManualTimeProvider clock) : base(clock)
    {
        _clock = clock;
        _documents = new(new DocumentStore(_db), (url, _) => Task.FromResult(_web.TryGetValue(url.AbsoluteUri, out var fetch) ? fetch
            : new PageFetch(url.AbsoluteUri, "text/html", null, null, null, DocumentProblems.RobotsDisallowed)), _clock);
        _service = Service(_documents);
    }

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected static string Url(int n) => $"https://{Host}/a/{n}";

    protected static DocumentId Id(int n) => DocumentId.Of(Url(n));

    protected static CaseUpload Upload(IReadOnlyDictionary<string, string> files, params string[] urls) =>
        new(files.ToDictionary(f => f.Key, f => System.Text.Encoding.UTF8.GetBytes(f.Value)), PageUrls: urls);

    protected static Task NoWrite() => Task.CompletedTask;

    protected void Serve(params int[] documents)
    {
        foreach (var n in documents)
        {
            var text = $"〔本報記者／臺北報導〕被告{Name}涉嫌詐欺，遭臺北地檢署提起公訴（第 {n} 則）。";
            _web[Url(n)] = new PageFetch(Url(n), "text/html", DocumentRecord.TextHash(text), "標題", text);
        }
    }

    protected CaseDocumentsService Service(IPublicDocuments documents, ICaseStore? cases = null) =>
        new(cases ?? _cases, new(cases ?? _cases, _caseService, new TxtCaseReader()), documents, new CaseDocumentsOptions { DocumentWait = TimeSpan.Zero }, _clock);

    protected JobDispatcher Worker(CaseDocumentsService? service = null, IJobStore? queue = null, int maxAttempts = 3) =>
        new(queue ?? _jobs, new BatchOptions { MaxAttempts = maxAttempts, RetryDelay = TimeSpan.Zero }, _clock,
            new CaseAnalysisJob(_cases, Gathering(service ?? _service), _caseService), _documents.Fetcher, service ?? _service);

    protected async Task<CaseId> CreateAsync(IEnumerable<int> urls, CaseDocumentsService? service = null)
    {
        var received = await (service ?? _service).ReceiveAsync(new("not-stored"), urls.Select(Url), Ct);
        var files = ListSearchFiles.Case(Name).Concat(received).ToDictionary();
        var created = await _caseService.CreateAsync("s-urls", new TriggerEventId("e-urls"), TxtCaseReader.ReadFiles(files), Ct, files);
        return created.CaseId;
    }

    protected async Task<JobItem?> JobAsync(CaseId caseId) => (await _db.JobsAsync(Ct)).LastOrDefault(job => job.CaseId == caseId && job.JobType == JobTypes.PinCaseDocuments);

    protected async Task<JobItem> RunUntilDoneAsync(JobDispatcher worker, CaseId caseId)
    {
        for (var round = 0; round < 6 && (await JobAsync(caseId))!.Status is JobStatus.Pending or JobStatus.Running; round++) await worker.RunOnceAsync(Ct);
        return (await JobAsync(caseId))!;
    }

    protected async Task DueAsync(string jobType, DateTimeOffset at, string payloadPart = "")
    {
        await using var c = await _db.OpenAsync(Ct);
        await c.ExecuteAsync("UPDATE job SET next_attempt_at = @at WHERE job_type = @jobType AND status = 'PENDING' AND payload LIKE '%' || @payloadPart || '%'",
            new { at = SqliteValues.FormatTime(at), jobType, payloadPart });
    }

    protected Task HoldAsync(string jobType, string payloadPart = "") => DueAsync(jobType, T0.AddYears(10), payloadPart);

    protected async Task<string> StoredPayloadAsync()
    {
        await using var c = await _db.OpenAsync(Ct);
        return await c.QuerySingleAsync<string>("SELECT payload FROM job WHERE job_type = 'PIN_CASE_DOCUMENTS'");
    }

    protected async Task<CaseWorkflowJob> PayloadAsync() => JsonSerializer.Deserialize<CaseWorkflowJob>(await StoredPayloadAsync(), AmlJson.Options)!;

    protected async Task<int> CurrentRevisionAsync(CaseId caseId) => (await _cases.GetAsync(caseId, Ct))!.CurrentRevision;

    protected async Task<AnalysisRecord> RevisionAsync(CaseId caseId, int revision) => (await _cases.GetAnalysisAsync(caseId, revision, Ct))!;

    protected static IEnumerable<(DocumentId Id, string Outcome)> Requested(AnalysisRecord revision) =>
        revision.Result.RequestedDocuments!.Select(p => (p.DocumentId, $"{(p.Status is { } s ? EnumCodes.Code(s) : null)} {(p.Use is { } u ? EnumCodes.Code(u) : null)}"));

    protected static IEnumerable<DocumentId> Read(AnalysisRecord revision) => revision.Result.Documents!.Select(p => p.DocumentId);
}
