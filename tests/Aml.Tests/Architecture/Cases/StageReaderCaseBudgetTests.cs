using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;
namespace Aml.Tests.Architecture.Cases;

/// <summary>
/// The stage models' budget and retries on one Case through the service and the store
/// (watchlist-and-adverse-information.md#three-readers): one language-model budget per analysis, and a batch job
/// retrying a missing stage answer until its last attempt writes.
/// </summary>
[Architecture(typeof(CaseService))]
public class StageReaderCaseBudgetTests : ServiceTestBase
{
    private sealed class Reader(string name, LegalStage stage) : IStageReader
    {
        public string Name => name;
        public StageAnswer? Read(string text, IReadOnlyList<string> names) => new(stage);
    }

    // GC-02's indicted Case with its one adverse hit three times, under three Profile ids, each with the news attached.
    private static Core.Cases.CaseInput ThreeHits()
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
            NewsByProfileId = ids.ToDictionary(i => i, i => (IReadOnlyList<Core.PartiesAndLists.Profiles.NewsItem>)[.. news.Select(n => n with { ProfileId = i })]),
        };
    }

    // A language model that takes all the time it is given, then answers CONVICTED (the rules read INDICTED), or nothing.
    private static BudgetedStageReader Slow(ManualTimeProvider clock, List<TimeSpan> given, bool answers) =>
        new("llm", (_, _, timeout) => { given.Add(timeout); clock.Advance(timeout); return answers ? new(LegalStage.Convicted) : null; },
            TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90));

    /// <summary>One budget for every language-model call of one analysis (docs/decisions.md#sources-and-list-types): timeout 60 s, budget 90 s, three hits.</summary>
    [Fact]
    public async Task A_slow_language_model_spends_one_budget_per_analysis_and_the_hits_past_it_go_without_its_answer()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var given = new List<TimeSpan>();
        var service = new CaseService(_cases, clock, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs), stageReaders: [Slow(clock, given, answers: true)]);
        var created = await service.CreateAsync("s-budget", new TriggerEventId("e-budget"), ThreeHits(), ct);

        Assert.Equal(1, created.CurrentRevision);
        Assert.Equal([TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(30)], given); // the third hit's model is not asked
        var conditions = (await _cases.GetAnalysisAsync(created.CaseId, 1, ct))!.Result.Hits.Select(h => Assert.Single(h.Conditions)).ToList();
        Assert.Equal([[StageVote.ReadersDisagree], [StageVote.ReadersDisagree], [StageVote.ReaderNoAnswer]], conditions.Select(c => c.ReasonCodes));
        Assert.Equal([LegalStage.Convicted, LegalStage.Convicted, null], conditions.Select(c => c.StageReaders![1].Stage));
        // The rules and one model that answered: the rules' stage; the hit whose answer is missing: UNKNOWN, no basis.
        Assert.Equal([(LegalStage.Indicted, StageBasis.Keyword), (LegalStage.Indicted, StageBasis.Keyword), (LegalStage.Unknown, (string?)null)],
            conditions.Select(c => (c.LegalStage, c.LegalStageBasis)));

        // A re-analysis has a budget of its own.
        given.Clear();
        Assert.Equal(2, (await service.ReanalyzeAsync(created.CaseId, ThreeHits(), ct))!.CurrentRevision);
        Assert.Equal([TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(30)], given);
    }

    /// <summary>
    /// A batch job whose language model's answers are missing is retried before it writes (pipeline-api-and-batch.md#durable-batch-execution):
    /// attempts 1 and 2 fail with STAGE_NO_ANSWER and write nothing. On attempt 3 the model answers and the revision has the
    /// voted stage; or it never answers, and the last attempt writes UNKNOWN with STAGE_READER_NO_ANSWER and the job succeeds,
    /// not DEAD_LETTER. The slow model's time stays within the budget, below the job's deadline, so no attempt is TIMEOUT.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_batch_job_retries_a_missing_stage_answer_and_its_last_attempt_writes(bool answersOnAttempt3)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var attempt = 0;
        var options = new BatchOptions();
        // Silent: takes all the time it is given, then no answer. Answering: INDICTED at once, as the rules and the classifier.
        var llm = new BudgetedStageReader("llm", (_, _, timeout) =>
        {
            if (answersOnAttempt3 && attempt == 3) return new(LegalStage.Indicted);
            clock.Advance(timeout);
            return null;
        }, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90));
        var service = new CaseService(_cases, clock, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs), stageReaders: [new Reader("classifier", LegalStage.Indicted), llm]);
        var stored = new StoredCases(_cases);
        var dispatcher = new JobDispatcher(_jobs, options, clock, new CaseAnalysisJob(service, new FakeCaseInputFiles(_ => ThreeHits())));
        var batch = new BatchService(_jobs, clock);
        var b = await batch.SubmitAsync([new BatchItemRequest("s-retry-" + answersOnAttempt3, "e-retry", new Dictionary<string, string>())], ct);

        for (attempt = 1; attempt <= 2; attempt++)
        {
            var start = clock.GetUtcNow();
            Assert.Equal(1, await dispatcher.RunOnceAsync(ct));
            Assert.True(clock.GetUtcNow() - start < options.Timeout);
            var failed = Assert.Single((await batch.GetAsync(b.BatchId, ct))!.Items);
            Assert.Equal((JobStatus.Pending, StageAnswerMissingException.Code, attempt, (CaseId?)null, (int?)null),
                (failed.Status, failed.ErrorCode, failed.AttemptCount, failed.CaseId, failed.AnalysisRevision));
            // While the job retries, its Case (the job's id) exists unanalysed: what GET /api/cases/{caseId} and its revisions show.
            var caseId = new CaseId(failed.JobId.Value);
            var summary = (await stored.GetSummaryAsync(caseId, ct))!;
            Assert.Equal((CaseStatus.Open, 0, (int?)null, (ScreeningAssessment?)null, "尚未分析", (IReadOnlyList<HitLine>?)null, (string?)null),
                (summary.Status, summary.CurrentRevision, summary.EffectiveRevision, summary.Result, summary.Conclusion, summary.Hits, summary.Revision));
            Assert.Null((await stored.GetDetailAsync(caseId, ct))!.Effective);
            Assert.Empty((await stored.GetRevisionsAsync(caseId, ct))!);
            clock.Advance(TimeSpan.FromMinutes(1)); // past the backoff (10 s, then 20 s)
        }
        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));

        var item = Assert.Single((await batch.GetAsync(b.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Succeeded, 3, (int?)1), (item.Status, item.AttemptCount, item.AnalysisRevision));
        var itemCase = item.CaseId!;
        Assert.Equal(1, (await _cases.GetAsync(itemCase, ct))!.CurrentRevision);
        var conditions = (await _cases.GetAnalysisAsync(itemCase, 1, ct))!.Result.Hits.Select(h => Assert.Single(h.Conditions)).ToList();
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
