using System.Collections.Concurrent;
using System.Text.Json;
using Aml.Core.Search;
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
    public async Task A_dead_lettered_search_job_fails_its_run_with_the_job_s_code()
    {
        var searches = Job(new(new FakeWebSearch(_ => throw new HttpRequestException("provider down"))));
        var run = (await searches.SubmitAsync(await CaseAsync(), Ct))!;
        var worker = Worker(searches, maxAttempts: 1);

        Assert.Equal(1, await worker.RunOnceAsync(Ct));
        var failed = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Failed, "EXCEPTION:HttpRequestException", T0), (failed.Status, failed.Problem, failed.CompletedAt));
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
        await _jobs.EnqueueAsync("j1", JobTypes.SearchWeb, "k1", "{\"searchId\":null}", T0, Ct);

        Assert.Equal(1, await Worker(Finding()).RunOnceAsync(Ct));

        var item = Assert.Single(await _db.JobsAsync(Ct));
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
