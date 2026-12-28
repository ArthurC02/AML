using System.Net;
using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Infra.PublicTextReading.Ollama;
using Aml.Services.Cases;
using Aml.Services.PublicTextReading.Stages;
using static Aml.Core.PublicTextReading.Stages.LegalStage;
using static Aml.Tests.Integration.Cases.AttachedNewsCase;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseService))]
public sealed class SecondLookCaseTests : ServiceTestBase
{
    private const string ItemOne = Name + "出席活動。";
    private const string ItemTwo = Name + "另出席會議。";

    [Theory]
    [InlineData("<html>Unavailable</html>", "NO_ANSWER")]
    [InlineData("""{"message":{}}""", "NO_ANSWER")]
    [InlineData("""{"message":{"content":"{\"answer\":\"uncertain\",\"quote\":\"\"}"}}""", "NOT_CONFIRMED")]
    [InlineData("""{"message":{"content":"{\"answer\":\"yes\",\"quote\":\"\\uD800\"}"}}""", "NOT_CONFIRMED")]
    public async Task An_unreadable_envelope_is_missing_but_an_unreadable_fact_is_not_confirmed(string body, string outcome)
    {
        var ct = TestContext.Current.CancellationToken;
        using var http = new HttpClient(new OllamaReply(body)) { BaseAddress = new Uri("http://ollama.test:11434") };
        var transport = new OllamaSecondLookReader(http, "gemma4");
        var clock = new ManualTimeProvider(T0);
        var failures = new List<Exception>();
        var (llm, classifier) = Readers(_ => Convicted, transport.ReadAsync, failure: failures.Add);
        var service = TestCases.Service(_cases, clock, classifier, llm);
        var c = await service.CreateAsync("bad-reply", new TriggerEventId("analyze"), Input(Indicts), ct);
        var condition = Assert.Single(Assert.Single((await _cases.GetAnalysisAsync(c.CaseId, 1, ct))!.Result.Alerts).Conditions);

        Assert.Equal((Unknown, StageBasis.VoteMajority), (condition.LegalStage, condition.LegalStageBasis));
        Assert.Equal(outcome, Assert.Single(condition.StageReaders!, r => r.Reader == "second-look").Outcome);
        AssertFailureShownOnlyWhenMissing(outcome, condition, failures);
    }

    private static void AssertFailureShownOnlyWhenMissing(string outcome, SourceCondition condition, List<Exception> failures)
    {
        if (outcome == "NO_ANSWER")
        {
            Assert.Equal([StageVote.ReadersDisagree, StageVote.ReaderNoAnswer], condition.ReasonCodes);
            Assert.Null(Assert.IsType<InvalidDataException>(Assert.Single(failures)).InnerException);
        }
        else
        {
            Assert.Equal([StageVote.ReadersDisagree], condition.ReasonCodes);
            Assert.Empty(failures);
        }
    }

    [Theory]
    [InlineData("decided", Indicted, StageBasis.VoteUnanimous, 0, new[] { StageVote.ReadersDisagree })]
    [InlineData("missing-first-vote", Unknown, null, 0, new[] { StageVote.ReadersDisagree, StageVote.ReaderNoAnswer })]
    [InlineData("same", Convicted, StageBasis.SecondLookConfirmed, 4, new[] { StageVote.ReadersDisagree, StageBasis.SecondLookConfirmed })]
    [InlineData("different", Unknown, null, 4, new[] { StageVote.ReadersDisagree, NewsStages.NewsItemsDiffer })]
    [InlineData("failed", Unknown, null, 3, new[] { StageVote.ReadersDisagree, StageVote.ReaderNoAnswer })]
    public async Task Several_items_are_revisited_in_order_only_without_an_existing_stage_or_missing_first_answer(
        string scenario, LegalStage stage, string? basis, int calls, string[] codes)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var first = scenario == "decided" ? Indicts : ItemOne;
        var seen = new List<string>();
        var (llm, classifier) = ReadersOf(scenario, seen);

        var service = TestCases.Service(_cases, clock, classifier, llm);
        var c = await service.CreateAsync(scenario, new TriggerEventId("analyze"), Input(first, ItemTwo), ct);
        var condition = Assert.Single(Assert.Single((await _cases.GetAnalysisAsync(c.CaseId, 1, ct))!.Result.Alerts).Conditions);
        Assert.Equal((stage, basis), (condition.LegalStage, condition.LegalStageBasis));
        Assert.Equal(codes, condition.ReasonCodes);
        Assert.Equal(2, classifier.Calls);
        Assert.Equal(calls, seen.Count);
        if (calls > 0) Assert.Equal(new[] { ItemOne, ItemOne }.Concat(Enumerable.Repeat(ItemTwo, calls - 2)), seen);
        var entries = condition.StageReaders!.Where(r => r.Reader == "second-look").ToArray();
        if (calls == 0) Assert.Empty(entries);
        else Assert.Equal([(1, "CONFIRMED"), (2, scenario == "failed" ? "NO_ANSWER" : "CONFIRMED")],
            entries.Select(r => (r.Item!.Value, r.Outcome)));
    }

    private static (BudgetedStageReader Llm, Reader Classifier) ReadersOf(string scenario, List<string> seen) =>
        Readers(text => (text, scenario) switch
        {
            (Indicts, _) => Indicted,
            (ItemTwo, "missing-first-vote") => null,
            (ItemTwo, "different") => Wanted,
            _ => Convicted,
        }, (q, _, _) =>
        {
            seen.Add(q.Passage);
            if (scenario == "failed" && q.Passage == ItemTwo) throw new HttpRequestException("not logged");
            return Task.FromResult<SecondLookReply?>(q.Verify ? new SecondLookReply.Verification("yes", "happened", q.Passage)
                : new SecondLookReply.Fact("yes", q.Passage));
        });

    private static (BudgetedStageReader Llm, Reader Classifier) Readers(Func<string, LegalStage?> stages,
        Func<SecondLookQuestion, TimeSpan, CancellationToken, Task<SecondLookReply?>> followUp, Action<Exception>? failure = null)
    {
        var llm = new BudgetedStageReader("llm", (_, _, _) => throw new InvalidOperationException("The first vote must be awaited."),
            TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90),
            (text, _, _, _) => Task.FromResult(stages(text) is { } stage ? new StageAnswer(stage) : null),
            new(new Embedding(_ => 1f), followUp, (e, _) => failure?.Invoke(e)));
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

    private sealed class OllamaReply(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
    }
}
