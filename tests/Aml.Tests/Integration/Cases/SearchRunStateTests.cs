using System.Collections.Concurrent;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Search;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Host;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseSearchJob))]
public sealed class SearchRunStateTests : SearchJobTestBase
{
    [Fact]
    public async Task A_dead_lettered_search_job_fails_its_run_with_the_job_s_code_and_a_rerun_completes_it()
    {
        var down = true;
        var searches = Job(new(new FakeWebSearch(_ => down ? throw new HttpRequestException("provider down") : FakeWebSearch.Results(Page))));
        var run = (await searches.SubmitAsync(await CaseAsync(), Ct))!;
        var worker = Worker(searches, maxAttempts: 1);

        Assert.Equal(1, await worker.RunOnceAsync(Ct));
        var failed = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Failed, "EXCEPTION:HttpRequestException", T0), (failed.Status, failed.Problem, failed.CompletedAt));

        down = false;
        Assert.Equal(1, await _jobs.RerunAsync(run.BatchId, _clock.GetUtcNow(), Ct));
        var requeued = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Queued, (string?)null, (DateTimeOffset?)null), (requeued.Status, requeued.Problem, requeued.CompletedAt));
        var done = await RunUntilSettledAsync(worker, run);
        Assert.Equal((SearchRunStatus.Completed, (string?)null, 2), (done.Status, done.Problem, done.Revision));
    }

    [Fact]
    public async Task A_rerun_puts_a_run_that_had_searched_back_to_waiting()
    {
        await ReadAsync(Page);
        var reads = 0;
        var broken = Job(new(FakeWebSearch.Finding(Page)) { ReadCase = files => ++reads <= 2 ? TxtCaseReader.ReadFiles(files) : throw new InvalidDataException("input unreadable") });
        var run = (await broken.SubmitAsync(await CaseAsync(), Ct))!;

        Assert.Equal(2, await Worker(broken, maxAttempts: 1).RunOnceAsync(Ct));
        var failed = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Failed, "EXCEPTION:InvalidDataException", true), (failed.Status, failed.Problem, failed.SearchedAt is not null));

        Assert.Equal(1, await _jobs.RerunAsync(run.BatchId, _clock.GetUtcNow(), Ct));
        var waiting = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Waiting, (string?)null, (DateTimeOffset?)null), (waiting.Status, waiting.Problem, waiting.CompletedAt));
        var done = await RunUntilSettledAsync(Worker(Finding(Page), maxAttempts: 1), run);
        Assert.Equal((SearchRunStatus.Completed, 2), (done.Status, done.Revision));
    }

    [Fact]
    public async Task Only_an_analysed_case_gets_a_search_and_each_request_is_a_run_of_its_own()
    {
        var caseId = await CaseAsync();
        await _cases.CreateAsync(CaseRevisions.Opened("case-r0", "e-r0"), Ct);
        var searches = Finding();

        Assert.Null(await searches.SubmitAsync(new CaseId("case-r0"), Ct));
        Assert.Null(await searches.SubmitAsync(new CaseId("no-such-case"), Ct));
        var first = (await searches.SubmitAsync(caseId, Ct))!;
        var second = (await searches.SubmitAsync(caseId, Ct))!;

        Assert.NotEqual(first.SearchId, second.SearchId);
        Assert.NotEqual(first.JobId, second.JobId);
        Assert.Equal((2, 2), (await CountAsync("search_run"), await CountAsync("job WHERE job_type = 'SEARCH_WEB'")));
    }

    [Theory]
    [InlineData("1950/1/1", true, ScreeningAssessment.NoHit, false)]
    [InlineData("1950/1/1", false, ScreeningAssessment.NoHit, true)]
    [InlineData("1980", true, ScreeningAssessment.Review, true)]
    public async Task A_case_that_came_with_news_and_is_concluded_gets_no_search(string listedBirth, bool news, ScreeningAssessment result, bool searched)
    {
        var files = ListSearchFiles.Case(Name, tableRows: ["90000021"]);
        files[ListSearchFiles.FileName("90000021")] = ListSearchFiles.Profile("90000021", [Name], [], dob: listedBirth);
        if (news) files["新聞資訊_90000021.txt"] = $"〔本報記者／臺北報導〕被告{Name}涉嫌詐欺，遭臺北地檢署提起公訴。";
        var created = await _caseService.CreateAsync("s-news", new TriggerEventId("e-news"), TxtCaseReader.ReadFiles(files), Ct, files);
        Assert.Equal(result, (await _cases.GetAnalysisAsync(created.CaseId, 1, Ct))!.CaseResult);

        if (searched) Assert.NotNull(await Finding().SubmitAsync(created.CaseId, Ct));
        else await Assert.ThrowsAsync<SearchNotNeededException>(() => Finding().SubmitAsync(created.CaseId, Ct));

        Assert.Equal(searched ? 1 : 0, await CountAsync("search_run"));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(DocumentOutcome.DocumentNotRead, true)]
    public async Task A_search_waits_for_the_pages_of_the_case_and_is_taken_when_one_could_not_be_read(DocumentOutcome? use, bool searched)
    {
        var files = ListSearchFiles.Case(Name);
        files[Contracts.Cases.CaseFiles.RequestedDocuments.FileName] = Contracts.Cases.CaseFiles.RequestedDocuments.Write([new(DocumentId.Of(Page), null, use)]);
        var created = await _caseService.CreateAsync("s-page", new TriggerEventId("e-page"), TxtCaseReader.ReadFiles(files), Ct, files);

        if (searched) Assert.NotNull(await Finding().SubmitAsync(created.CaseId, Ct));
        else await Assert.ThrowsAsync<SearchNotNeededException>(() => Finding().SubmitAsync(created.CaseId, Ct));
    }

    [Fact]
    public async Task A_search_job_on_a_host_without_a_provider_fails_its_run_as_JOB_NOT_ON_THIS_HOST()
    {
        var run = (await Finding().SubmitAsync(await CaseAsync(), Ct))!;

        Assert.Equal(1, await new JobDispatcher(_jobs, new BatchOptions(), _clock, _documents.Fetcher).RunOnceAsync(Ct));

        var failed = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Failed, "JOB_NOT_ON_THIS_HOST"), (failed.Status, failed.Problem));
    }

    [Fact]
    public async Task A_job_naming_no_run_is_dead_lettered_as_an_invalid_payload()
    {
        await _jobs.EnqueueAsync("j1", JobTypes.SearchWeb, "b1", "k1", "{\"searchId\":null}", T0, Ct);

        Assert.Equal(1, await Worker(Finding()).RunOnceAsync(Ct));

        var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), Ct));
        Assert.Equal((JobStatus.DeadLetter, JobOutcome.InvalidPayload, 1), (item.Status, item.ErrorCode, item.AttemptCount));
    }

    [Fact]
    public async Task A_write_intent_round_trips_only_from_the_lease_owner()
    {
        var run = (await Finding().SubmitAsync(await CaseAsync(), Ct))!;
        await _db.HoldAsync(run.JobId, Ct);
        var intent = new SearchWriteIntent(3, [new("搜尋網頁_a.json", "AB"), new("搜尋網頁_b.json", "CD")]);
        Assert.False(await _searches.SaveIntentAsync(run.SearchId, intent, "another", Ct));
        Assert.Null(await _searches.GetIntentAsync(run.SearchId, Ct));

        Assert.True(await _searches.SaveIntentAsync(run.SearchId, intent, SearchAttempts.Owner, Ct));
        Assert.True(await _searches.SaveAsync(run with { Status = SearchRunStatus.Waiting }, SearchAttempts.Owner, Ct));

        var read = (await _searches.GetIntentAsync(run.SearchId, Ct))!;
        Assert.Equal(3, read.BasisRevision);
        Assert.Equal(intent.Files, read.Files);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_name_reaches_only_the_provider_s_queries_and_the_stored_run(bool providerThrows)
    {
        using var activities = new StoppedActivities(AmlTelemetry.Name);
        _texts[Page] = "〔本報記者／臺北報導〕被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。";
        var provider = new FakeWebSearch(q => providerThrows ? throw new HttpRequestException($"provider refused {q}") : FakeWebSearch.Results(Page));
        var told = new ConcurrentQueue<string>();
        var searches = Job(new(provider) { Observe = p => told.Enqueue(p.ToString()) });
        var worker = Worker(searches, maxAttempts: 1);
        worker.Warn = told.Enqueue;
        var run = (await searches.SubmitAsync(await CaseAsync(), Ct))!;

        var done = await RunUntilSettledAsync(worker, run);

        Assert.Equal(providerThrows ? (SearchRunStatus.Failed, "EXCEPTION:HttpRequestException") : (SearchRunStatus.Completed, null), (done.Status, done.Problem));
        Assert.NotEmpty(provider.Queries);
        Assert.All(provider.Queries, q => Assert.Contains(Name, q, StringComparison.Ordinal));
        Assert.Equal(!providerThrows, Assert.Single(await RowsAsync("search_run"), r => r.StartsWith("run_json=", StringComparison.Ordinal)).Contains(Escaped, StringComparison.Ordinal));
        var jobs = await RowsAsync("job");
        Assert.Contains($"payload={{\"searchId\":\"{run.SearchId}\"}}", jobs);
        Assert.Contains($"error_code={done.Problem}", jobs);
        Assert.Equal(providerThrows ? 0 : 1, await CountAsync("document"));
        var seen = activities.Seen.SelectMany(a => a.TagObjects.Select(t => $"{a.OperationName} {t.Key}={t.Value}")).ToList();
        Assert.Contains($"SearchWeb aml.search_id={run.SearchId}", seen);
        Assert.All([.. jobs, .. await RowsAsync("document"), .. told, .. seen, JsonSerializer.Serialize(await JobOfAsync(run), AmlJson.Options)], NamesNobody);
    }

    private static readonly string Escaped = JsonSerializer.Serialize(Name, AmlJson.Options).Trim('"');

    private static void NamesNobody(string s)
    {
        Assert.DoesNotContain(Name, s, StringComparison.Ordinal);
        Assert.DoesNotContain(Escaped, s, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<List<string>> RowsAsync(string table)
    {
        await using var c = await _db.OpenAsync(Ct);
        return [.. (await c.QueryAsync("SELECT * FROM " + table)).Cast<IDictionary<string, object>>().SelectMany(r => r.Select(col => $"{col.Key}={col.Value}"))];
    }
}
