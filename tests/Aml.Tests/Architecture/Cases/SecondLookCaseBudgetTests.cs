using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.State;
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
        var (asked, embedded) = (0, 0);
        var failures = new List<Type>();
        var (llm, classifier) = Readers(clock, _ => Convicted, (_, _, _) =>
        {
            asked++;
            return Task.FromResult<SecondLookReply?>(null);
        }, firstSeconds: 45, failure: e => failures.Add(e.GetType()),
            embedding: new Embedding(_ => { embedded++; return 1f; }));
        var cases = TestCases.Service(_cases, clock, classifier, llm);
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
        var cases = TestCases.Service(_cases, clock, classifier, llm);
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

    private sealed class SecondLooks(string outcome, ManualTimeProvider clock)
    {
        public List<(SecondLookQuestion Question, TimeSpan Limit, CancellationToken Token)> Seen { get; } = [];

        public Task<SecondLookReply?> AnswerAsync(SecondLookQuestion q, TimeSpan limit, CancellationToken token)
        {
            Seen.Add((q, limit, token));
            if (Seen.Count == 1) clock.Advance(TimeSpan.FromSeconds(25));
            if (q.Verify && outcome == "NO_ANSWER") throw new TimeoutException();
            return Task.FromResult<SecondLookReply?>(q.Verify ? Verification() : Fact());
        }

        private SecondLookReply.Verification Verification() => new(outcome == "CONFIRMED" ? "yes" : "other_person", "happened", Indicts);

        private SecondLookReply.Fact Fact() => new(Seen.Count == 1 ? "yes" : "no", Indicts);
    }

    [Theory]
    [InlineData("CONFIRMED", Convicted, StageBasis.SecondLookConfirmed)]
    [InlineData("NOT_CONFIRMED", Unknown, StageBasis.VoteMajority)]
    [InlineData("NO_ANSWER", Unknown, StageBasis.VoteMajority)]
    public async Task The_stored_case_uses_the_second_look_only_when_verified(string outcome, LegalStage stage, string basis)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var looks = new SecondLooks(outcome, clock);
        var seen = looks.Seen;
        var (llm, classifier) = Readers(clock, _ => Convicted, looks.AnswerAsync, firstSeconds: 30);
        var c = await TestCases.Service(_cases, clock, classifier, llm).CreateAsync("follow-up", new TriggerEventId("analyze"), Input(Indicts), ct);
        var revision = (await _cases.GetAnalysisAsync(c.CaseId, 1, ct))!;
        var stored = Assert.Single(revision.Result.Alerts);
        var condition = Assert.Single(stored.Conditions);

        Assert.Equal([60, 35, 35], seen.Select(x => x.Limit.TotalSeconds));
        Assert.All(seen, x =>
        {
            Assert.Equal(ct, x.Token);
            Assert.Equal(x.Question.Verify ? Name : "1：" + Name, x.Question.Person);
        });
        Assert.Equal(1, classifier.Calls);
        Assert.Equal((stage, basis), (condition.LegalStage, condition.LegalStageBasis));
        TheConditionTellsTheOutcome(condition, outcome);
        TheSummaryTellsTheOutcome(revision, outcome);
        TheResultIsTheVotesOwn(revision, stored, verifies: outcome == "CONFIRMED");
    }

    private static void TheConditionTellsTheOutcome(SourceCondition condition, string outcome)
    {
        var verifies = outcome == "CONFIRMED";
        var noAnswer = outcome == "NO_ANSWER";
        Assert.Equal(outcome switch
        {
            "CONFIRMED" => [StageVote.ReadersDisagree, StageBasis.SecondLookConfirmed],
            "NO_ANSWER" => [StageVote.ReadersDisagree, StageVote.ReaderNoAnswer],
            _ => new[] { StageVote.ReadersDisagree },
        }, condition.ReasonCodes);
        var entry = Assert.Single(condition.StageReaders!, r => r.Reader == "second-look");
        Assert.Equal(("CLASSIFIER_LLM", outcome, verifies ? Convicted : (LegalStage?)null, noAnswer ? null : Indicts, noAnswer ? (bool?)null : true, (int?)null),
            (entry.Pattern, entry.Outcome, entry.Stage, entry.Quote, entry.QuoteInText, entry.Item));
    }

    private static void TheSummaryTellsTheOutcome(AnalysisRecord revision, string outcome)
    {
        var summary = Assert.Single(revision.Explanation!.Alerts).Summary.ExternalData;
        Assert.Contains(outcome switch
        {
            "CONFIRMED" => "second-look CONVICTED",
            "NO_ANSWER" => "second-look 回答缺值（NO_ANSWER）",
            _ => "second-look 查核未成立（NOT_CONFIRMED）",
        }, summary, StringComparison.Ordinal);
    }

    private static void TheResultIsTheVotesOwn(AnalysisRecord revision, AlertResult stored, bool verifies)
    {
        var condition = stored.Conditions[0];
        var baselineReaders = new IStageReader[] { new Reader("classifier", _ => Convicted), new Reader("llm", _ => Convicted) };
        var baselineAnalysis = CaseAnalyzer.Analyze(Input(verifies ? Convicts : Indicts), TestDates.AsOf, stageReaders: baselineReaders);
        var baseline = Assert.Single(baselineAnalysis.Alerts);
        Assert.Equal(verifies ? StageBasis.VoteUnanimous : StageBasis.VoteMajority, Assert.Single(baseline.Conditions).LegalStageBasis);
        Assert.Equal((baseline.Conditions[0].Status, baseline.PairResult, baselineAnalysis.CaseResult()),
            (condition.Status, stored.PairResult, revision.CaseResult));
    }
}
