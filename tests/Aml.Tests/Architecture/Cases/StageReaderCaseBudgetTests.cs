using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Llm;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;
namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseService))]
public class StageReaderCaseBudgetTests : ServiceTestBase
{
    private static Core.Cases.CaseInput ThreeAlerts()
    {
        var files = GoldenCaseFiles.Read("GC-02");
        const string News = "新聞資訊_90000021.txt";
        files[News] = files[News].Replace("檢方已分案偵辦。", "檢方已起訴林美玲。", StringComparison.Ordinal);
        var one = TxtCaseReader.ReadFiles(files);
        var (id, news) = Assert.Single(one.NewsByProfileId);
        ProfileId[] ids = [id, new(id + "1"), new(id + "2")];
        return one with
        {
            Rows = [.. one.Rows.Where(r => r.ProfileId != id), .. ids.SelectMany(i => one.Rows.Where(r => r.ProfileId == id).Select(r => r with { ProfileId = i }))],
            Profiles = ids.ToDictionary(i => i, i => one.Profiles[id] with { ProfileKey = ProfileKey.Of("DJ:" + i) }),
            NewsByProfileId = ids.ToDictionary(i => i, _ => news),
        };
    }

    private static FakeStageReader Slow(ManualTimeProvider clock, LegalStage? answer) => FakeStageReader.Llm(call =>
    {
        clock.Advance(call.Timeout);
        return Task.FromResult(answer is { } stage ? new StageAnswer(stage) : null);
    });

    [Fact]
    public async Task A_slow_language_model_spends_one_budget_per_analysis_and_the_alerts_past_it_go_without_its_answer()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var llm = Slow(clock, LegalStage.Convicted);
        var service = TestCases.Service(_cases, clock, llm);
        var created = await service.CreateAsync("s-budget", new TriggerEventId("e-budget"), ThreeAlerts(), ct);

        Assert.Equal(1, created.CurrentRevision);
        Assert.Equal([60, 30], llm.Calls.Select(c => c.Timeout.TotalSeconds));
        var conditions = (await _cases.GetAnalysisAsync(created.CaseId, 1, ct))!.Result.Alerts.Select(h => Assert.Single(h.Conditions)).ToList();
        Assert.Equal([[StageVote.ReadersDisagree], [StageVote.ReadersDisagree], [StageVote.ReaderNoAnswer]], conditions.Select(c => c.ReasonCodes));
        Assert.Equal([LegalStage.Convicted, LegalStage.Convicted, null], conditions.Select(c => c.StageReaders![1].Stage));
        Assert.Equal([(LegalStage.Indicted, StageBasis.Keyword), (LegalStage.Indicted, StageBasis.Keyword), (LegalStage.Unknown, (string?)null)],
            conditions.Select(c => (c.LegalStage, c.LegalStageBasis)));

        Assert.Equal(2, (await service.ReanalyzeAsync(created.CaseId, ThreeAlerts(), ct))!.CurrentRevision);
        Assert.Equal([60, 30, 60, 30], llm.Calls.Select(c => c.Timeout.TotalSeconds));
    }

    [Fact]
    public async Task A_cancellation_during_a_call_starts_no_further_call_and_writes_nothing()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var server = new HeldServer(cts);
        using var http = new HttpClient(server) { BaseAddress = new Uri("http://ollama.test:11434") };
        var service = TestCases.Service(_cases, TimeProvider.System, new LlmStageReader(new LlmChat(http, "gemma4"), FakeStageReader.LlmLimits));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.CreateAsync("s-cancel", new TriggerEventId("e-cancel"), ThreeAlerts(), cts.Token, caseId: new CaseId("c-cancel")));

        Assert.Equal(1, server.Calls);
        Assert.Equal(0, (await _cases.GetAsync(new CaseId("c-cancel"), TestContext.Current.CancellationToken))!.CurrentRevision);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_batch_job_retries_a_missing_stage_answer_and_its_last_attempt_writes(bool answersOnAttempt3)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var attempt = 0;
        var llm = Answering(clock, () => answersOnAttempt3 && attempt == 3);
        var service = TestCases.Service(_cases, clock, new FakeStageReader("classifier", LegalStage.Indicted), llm);
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions(), clock, TestCases.AnalysisJob(_db, service, new FakeCaseInputFiles(_ => ThreeAlerts())));
        var batch = new BatchService(_jobs, clock);
        var b = await batch.SubmitAsync([new BatchItemRequest("s-retry-" + answersOnAttempt3, "e-retry", new Dictionary<string, string>())], ct);

        for (attempt = 1; attempt <= 2; attempt++) await AttemptWritesNothingAsync(new(dispatcher, batch, b.BatchId), clock, attempt);
        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));

        var item = Assert.Single((await batch.GetAsync(b.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Succeeded, 3, (int?)1), (item.Status, item.AttemptCount, item.AnalysisRevision));
        var itemCase = item.CaseId!;
        Assert.Equal(1, (await _cases.GetAsync(itemCase, ct))!.CurrentRevision);
        await TheThreeConditionsAreAsync(itemCase, answersOnAttempt3, ct);
    }

    private static FakeStageReader Answering(ManualTimeProvider clock, Func<bool> answers) => FakeStageReader.Llm(call =>
    {
        if (answers()) return Task.FromResult<StageAnswer?>(new(LegalStage.Indicted));
        clock.Advance(call.Timeout);
        return Task.FromResult<StageAnswer?>(null);
    });

    private sealed record Submitted(JobDispatcher Dispatcher, BatchService Batch, BatchId BatchId);

    private async Task AttemptWritesNothingAsync(Submitted job, ManualTimeProvider clock, int attempt)
    {
        var ct = TestContext.Current.CancellationToken;
        var (dispatcher, batch, batchId) = job;
        var options = new BatchOptions();
        var start = clock.GetUtcNow();
        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));
        Assert.True(clock.GetUtcNow() - start < options.Timeout);
        var failed = Assert.Single((await batch.GetAsync(batchId, ct))!.Items);
        Assert.Equal((JobStatus.Pending, StageAnswerMissingException.Code, attempt, (CaseId?)null, (int?)null),
            (failed.Status, failed.ErrorCode, failed.AttemptCount, failed.CaseId, failed.AnalysisRevision));
        var caseId = new CaseId(failed.JobId.Value);
        var summary = (await _storedCases.GetSummaryAsync(caseId, ct))!;
        Assert.Equal((CaseStatus.Open, 0, (int?)null, (ScreeningAssessment?)null, "尚未分析", (IReadOnlyList<AlertLine>?)null, (string?)null),
            (summary.Status, summary.CurrentRevision, summary.EffectiveRevision, summary.Result, summary.Conclusion, summary.Alerts, summary.Revision));
        Assert.Null((await _storedCases.GetDetailAsync(caseId, ct))!.Effective);
        Assert.Empty((await _storedCases.GetRevisionsAsync(caseId, ct))!);
        clock.Advance(TimeSpan.FromMinutes(1));
    }

    private async Task TheThreeConditionsAreAsync(CaseId itemCase, bool answersOnAttempt3, CancellationToken ct)
    {
        var conditions = (await _cases.GetAnalysisAsync(itemCase, 1, ct))!.Result.Alerts.Select(h => Assert.Single(h.Conditions)).ToList();
        Assert.Equal(3, conditions.Count);
        if (answersOnAttempt3)
            Assert.All(conditions, c => Assert.Equal((LegalStage.Indicted, StageBasis.VoteUnanimous, 0), (c.LegalStage, c.LegalStageBasis, c.ReasonCodes.Count)));
        else
            Assert.All(conditions, c =>
            {
                Assert.Equal((LegalStage.Unknown, (string?)null), (c.LegalStage, c.LegalStageBasis));
                Assert.Equal([StageVote.ReaderNoAnswer], c.ReasonCodes);
                Assert.Null(c.StageReaders![2].Stage);
            });
    }
}
