using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static Aml.Core.PublicTextReading.Stages.LegalStage;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseService))]
public sealed class SecondLookCaseBudgetTests : ServiceTestBase
{
    private const string Name = "張文華";
    private const string Indicts = "檢方今日起訴張文華。";
    private const string Convicts = "臺北地方法院今天依業務侵占罪判處張文華有期徒刑一年。";
    private const string ItemOne = Name + "出席活動。";
    private const string ItemTwo = Name + "另出席會議。";

    [Fact]
    public async Task A_spent_first_stage_budget_retries_the_batch_and_never_asks_the_second_look()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var asked = 0;
        var embedded = 0;
        var failures = new List<Type>();
        // Two first votes at 45 seconds each leave no time for either follow-up.
        var (llm, classifier) = Readers(clock, _ => Convicted, (_, _, _) =>
        {
            asked++;
            return Task.FromResult<SecondLookReply?>(null);
        }, firstSeconds: 45, failure: e => failures.Add(e.GetType()),
            embedding: new Embedding(_ => { embedded++; return 1f; }));
        var cases = new CaseService(_cases, clock, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs), stageReaders: [classifier, llm]);
        var batch = new BatchService(_jobs, clock);
        var queued = await batch.SubmitAsync([new BatchItemRequest("budget", "analyze", new Dictionary<string, string>())], ct);

        Assert.Equal(1, await new JobDispatcher(_jobs, new BatchOptions(), clock, new CaseAnalysisJob(cases, new FakeCaseInputFiles(_ => Input(ItemOne, ItemTwo)))).RunOnceAsync(ct));

        var item = Assert.Single((await batch.GetAsync(queued.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Pending, StageAnswerMissingException.Code), (item.Status, item.ErrorCode));
        Assert.Equal(0, (await _cases.GetAsync(new CaseId(item.JobId.Value), ct))!.CurrentRevision);
        Assert.Equal(0, asked);
        Assert.Equal(0, embedded);
        Assert.Equal([typeof(StageBudgetSpentException), typeof(StageBudgetSpentException)], failures);
    }

    [Fact]
    public async Task Cancellation_of_an_awaited_follow_up_stops_the_analysis_without_writing()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var clock = new ManualTimeProvider(T0);
        var calls = 0;
        var (llm, classifier) = Readers(clock, _ => Convicted, async (_, _, token) =>
        {
            calls++;
            await cts.CancelAsync();
            token.ThrowIfCancellationRequested();
            return null;
        });
        var cases = new CaseService(_cases, clock, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs), stageReaders: [classifier, llm]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cases.CreateAsync("cancel", new TriggerEventId("analyze"), Input(ItemOne, ItemTwo), cts.Token, caseId: new CaseId("cancel")));
        Assert.Equal(1, calls);
        Assert.Equal(0, (await _cases.GetAsync(new CaseId("cancel"), TestContext.Current.CancellationToken))!.CurrentRevision);
    }

    private static CaseInput Input(params string[] news)
    {
        var customer = new ScreenedSubject(SubjectRole.Customer, null, [Name], Gender.Male, null, ["TW"], null, null, null, null, [], []);
        var profile = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, [Name], [], ["TW"], [], [new("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);
        return new(customer, [new(Name, new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = profile },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>> { [new("1")] = [.. news.Select(t => new NewsItem(new("1"), null, "", null, new PartialDate(2026, 5, 20), t))] }, []);
    }

    private static (BudgetedStageReader Llm, Reader Classifier) Readers(ManualTimeProvider clock, Func<string, LegalStage?> stages,
        Func<SecondLookQuestion, TimeSpan, CancellationToken, Task<SecondLookReply?>> followUp, int firstSeconds = 0, Action<Exception>? failure = null,
        IStageEmbedding? embedding = null)
    {
        var llm = new BudgetedStageReader("llm", (_, _, _) => throw new InvalidOperationException("The first vote must be awaited."),
            TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90), (text, _, _, _) =>
            {
                clock.Advance(TimeSpan.FromSeconds(firstSeconds));
                return Task.FromResult(stages(text) is { } stage ? new StageAnswer(stage) : null);
            }, new(embedding ?? new Embedding(_ => 1f), followUp, (e, _) => failure?.Invoke(e)));
        return (llm, new Reader("classifier", text => stages(text) ?? Convicted));
    }

    private sealed class Reader(string name, Func<string, LegalStage> stage) : IStageReader
    {
        public string Name => name;
        public int Calls { get; private set; }
        public StageAnswer Read(string text, IReadOnlyList<string> names)
        {
            Calls++;
            return new(stage(text));
        }
    }

    [Theory]
    [InlineData("CONFIRMED", Convicted, StageBasis.SecondLookConfirmed)]
    [InlineData("NOT_CONFIRMED", Unknown, StageBasis.VoteMajority)]
    [InlineData("NO_ANSWER", Unknown, StageBasis.VoteMajority)]
    public async Task The_stored_case_uses_the_second_look_only_when_verified(string outcome, LegalStage stage, string basis)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var verifies = outcome == "CONFIRMED";
        var noAnswer = outcome == "NO_ANSWER";
        var seen = new List<(SecondLookQuestion Question, TimeSpan Limit, CancellationToken Token)>();
        var (llm, classifier) = Readers(clock, _ => Convicted, (q, limit, token) =>
        {
            seen.Add((q, limit, token));
            if (seen.Count == 1) clock.Advance(TimeSpan.FromSeconds(25));
            if (q.Verify && noAnswer) throw new TimeoutException();
            return Task.FromResult<SecondLookReply?>(q.Verify ? new SecondLookReply.Verification(verifies ? "yes" : "other_person", "happened", Indicts)
                : new SecondLookReply.Fact(seen.Count == 1 ? "yes" : "no", Indicts));
        }, firstSeconds: 30);
        var service = new CaseService(_cases, clock, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs), stageReaders: [classifier, llm]);
        var input = Input(Indicts);
        var c = await service.CreateAsync("follow-up", new TriggerEventId("analyze"), input, ct);
        var revision = (await _cases.GetAnalysisAsync(c.CaseId, 1, ct))!;
        var stored = Assert.Single(revision.Result.Hits);
        var condition = Assert.Single(stored.Conditions);

        Assert.Equal([60, 35, 35], seen.Select(x => x.Limit.TotalSeconds));
        Assert.All(seen, x =>
        {
            Assert.Equal(ct, x.Token);
            Assert.Equal(x.Question.Verify ? Name : "1：" + Name, x.Question.Person);
        });
        Assert.Equal(1, classifier.Calls);
        Assert.Equal((stage, basis), (condition.LegalStage, condition.LegalStageBasis));
        Assert.Equal(outcome switch
        {
            "CONFIRMED" => [StageVote.ReadersDisagree, StageBasis.SecondLookConfirmed],
            "NO_ANSWER" => [StageVote.ReadersDisagree, StageVote.ReaderNoAnswer],
            _ => new[] { StageVote.ReadersDisagree },
        }, condition.ReasonCodes);
        var entry = Assert.Single(condition.StageReaders!, r => r.Reader == "second-look");
        Assert.Equal(("CLASSIFIER_LLM", outcome, verifies ? Convicted : (LegalStage?)null, noAnswer ? null : Indicts, noAnswer ? (bool?)null : true, (int?)null),
            (entry.Pattern, entry.Outcome, entry.Stage, entry.Quote, entry.QuoteInText, entry.Item));
        var summary = Assert.Single(revision.Explanation!.Hits).Summary.ExternalData;
        Assert.Contains(outcome switch
        {
            "CONFIRMED" => "second-look CONVICTED",
            "NO_ANSWER" => "second-look 回答缺值（NO_ANSWER）",
            _ => "second-look 查核未成立（NOT_CONFIRMED）",
        }, summary, StringComparison.Ordinal);

        var baselineReaders = new IStageReader[] { new Reader("classifier", _ => Convicted), new Reader("llm", _ => Convicted) };
        var baselineAnalysis = CaseAnalyzer.Analyze(verifies ? Input(Convicts) : input, TestDates.AsOf, stageReaders: baselineReaders);
        var baseline = Assert.Single(baselineAnalysis.Hits);
        Assert.Equal(verifies ? StageBasis.VoteUnanimous : StageBasis.VoteMajority, Assert.Single(baseline.Conditions).LegalStageBasis);
        Assert.Equal((baseline.Conditions[0].Status, baseline.PairResult, CaseLifecycle.Aggregate(baselineAnalysis)),
            (condition.Status, stored.PairResult, revision.CaseResult));
    }
}
