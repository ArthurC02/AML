using System.Net;
using Aml.Core.Cases;
using Aml.Core.PartiesAndLists;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Models;
using Aml.Services.Cases;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading;
using Aml.Tests.Unit.Screening;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Aml.Core.PublicTextReading.Stages.LegalStage;

namespace Aml.Tests.Integration.Screening;

public sealed class SecondLookCaseTests : ServiceTestBase
{
    private const string Name = "張文華";
    private const string Indicts = "檢方今日起訴張文華。";
    private const string Convicts = "臺北地方法院今天依業務侵占罪判處張文華有期徒刑一年。";
    private const string ItemOne = Name + "出席活動。";
    private const string ItemTwo = Name + "另出席會議。";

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
        var service = new CaseService(_cases, clock, TestDates.Taipei, "test", stageReaders: [classifier, llm]);
        var input = Input(Indicts);
        var c = await service.CreateAsync("follow-up", "analyze", input, ct);
        var revision = (await service.GetAnalysisAsync(c.CaseId, 1, ct))!;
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
        var (llm, classifier) = Readers(clock, _ => Convicted, transport.ReadAsync, failure: failures.Add);
        var service = new CaseService(_cases, clock, TestDates.Taipei, "test", stageReaders: [classifier, llm]);
        var c = await service.CreateAsync("bad-reply", "analyze", Input(Indicts), ct);
        var condition = Assert.Single(Assert.Single((await service.GetAnalysisAsync(c.CaseId, 1, ct))!.Result.Hits).Conditions);

        Assert.Equal((Unknown, StageBasis.VoteMajority), (condition.LegalStage, condition.LegalStageBasis));
        Assert.Equal(outcome, Assert.Single(condition.StageReaders!, r => r.Reader == "second-look").Outcome);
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
    [InlineData("false", true)]
    [InlineData("true", false)]
    public async Task The_host_keeps_the_first_vote_when_the_switch_is_off_or_the_embedding_directory_is_absent(string enabled, bool embeddingConfigured)
    {
        var ct = TestContext.Current.CancellationToken;
        var upstream = WebApplication.CreateSlimBuilder();
        upstream.Logging.ClearProviders();
        upstream.WebHost.UseUrls("http://127.0.0.1:0");
        await using var ollama = upstream.Build();
        var calls = 0;
        ollama.MapPost("/api/chat", () =>
        {
            Interlocked.Increment(ref calls);
            return Results.Json(new { message = new { content = """{"persons":[{"id":"1","stage":"CONVICTED","quote":""}]}""" } });
        });
        await ollama.StartAsync(ct);

        // A synthetic ONNX graph with the three BERT inputs and one constant logit, not a trained model.
        const string graph = "CAg6rgESD0Fsd2F5c0NvbnZpY3RlZCoSCAEQAUIGbG9naXRzSgQAAIA/WiEKCWlucHV0X2lkcxIUChIIBxIOCgIIAQoIEgZsZW5ndGhaJgoOYXR0ZW50aW9uX21hc2sSFAoSCAcSDgoCCAEKCBIGbGVuZ3RoWiYKDnRva2VuX3R5cGVfaWRzEhQKEggHEg4KAggBCggSBmxlbmd0aGIUCgZsb2dpdHMSCgoICAESBAoCCAFCAhAN";
        var directory = Directory.CreateTempSubdirectory("aml-stage-test-").FullName;
        var model = Path.Combine(directory, "model.onnx");
        var vocab = Path.Combine(directory, "vocab.txt");
        var labels = Path.Combine(directory, "labels.json");
        try
        {
            await File.WriteAllBytesAsync(model, Convert.FromBase64String(graph), ct);
            await File.WriteAllTextAsync(vocab, "[PAD]\n[unused1]\n[unused2]\n[UNK]\n[CLS]\n[SEP]\n", ct);
            await File.WriteAllTextAsync(labels, """{"labels":["CONVICTED"],"max_length":256}""", ct);
            await using var api = new ApiHost();
            await using var host = api.WithWebHostBuilder(b => b
                .UseSetting("StageModels:ClassifierDirectory", directory)
                .UseSetting("StageModels:LlmUrl", ollama.Urls.Single())
                .UseSetting("StageModels:LlmModel", "gemma4")
                .UseSetting("StageModels:SecondLook", enabled)
                .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["StageModels:EmbeddingDirectory"] = embeddingConfigured ? directory : null,
                })));
            using var classifier = Assert.Single(host.Services.GetServices<IStageReader>().OfType<OnnxStageClassifier>());
            var service = host.Services.GetRequiredService<CaseService>();
            var c = await service.CreateAsync("second-look-off", "analyze", Input(Indicts), ct);
            var condition = Assert.Single(Assert.Single((await service.GetAnalysisAsync(c.CaseId, 1, ct))!.Result.Hits).Conditions);

            Assert.Equal(1, calls);
            Assert.Equal((Unknown, StageBasis.VoteMajority), (condition.LegalStage, condition.LegalStageBasis));
            Assert.Equal([StageVote.ReadersDisagree], condition.ReasonCodes);
            Assert.Equal([("rules", (LegalStage?)Indicted), ("classifier", Convicted), ("llm", Convicted)],
                condition.StageReaders!.Select(r => (r.Reader, r.Stage)));
        }
        finally
        {
            foreach (var file in new[] { model, vocab, labels }) File.Delete(file);
            Directory.Delete(directory);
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
        var (llm, classifier) = Readers(clock, text => text == Indicts ? Indicted
            : text == ItemTwo && scenario == "missing-first-vote" ? null
            : text == ItemTwo && scenario == "different" ? Wanted : Convicted, (q, _, _) =>
        {
            seen.Add(q.Passage);
            if (scenario == "failed" && q.Passage == ItemTwo) throw new HttpRequestException("not logged");
            return Task.FromResult<SecondLookReply?>(q.Verify ? new SecondLookReply.Verification("yes", "happened", q.Passage)
                : new SecondLookReply.Fact("yes", q.Passage));
        });

        var service = new CaseService(_cases, clock, TestDates.Taipei, "test", stageReaders: [classifier, llm]);
        var c = await service.CreateAsync(scenario, "analyze", Input(first, ItemTwo), ct);
        var condition = Assert.Single(Assert.Single((await service.GetAnalysisAsync(c.CaseId, 1, ct))!.Result.Hits).Conditions);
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
            embedding: new SecondLookTests.Embedding(_ => { embedded++; return 1f; }));
        var cases = new CaseService(_cases, clock, TestDates.Taipei, "test", stageReaders: [classifier, llm]);
        var batch = new BatchService(_jobs, new BatchOptions(), clock, new CaseAnalysisJob(cases, _ => Input(ItemOne, ItemTwo)));
        var queued = await batch.SubmitAsync([new BatchItemRequest("budget", "analyze", new Dictionary<string, string>())], ct);

        Assert.Equal(1, await batch.RunOnceAsync(ct));

        var item = Assert.Single((await batch.GetAsync(queued.BatchId, ct))!.Items);
        Assert.Equal((JobStatus.Pending, StageAnswerMissingException.Code), (item.Status, item.ErrorCode));
        Assert.Equal(0, (await cases.GetAsync(item.JobId, ct))!.CurrentRevision);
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
        var cases = new CaseService(_cases, clock, TestDates.Taipei, "test", stageReaders: [classifier, llm]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cases.CreateAsync("cancel", "analyze", Input(ItemOne, ItemTwo), cts.Token, caseId: "cancel"));
        Assert.Equal(1, calls);
        Assert.Equal(0, (await cases.GetAsync("cancel", TestContext.Current.CancellationToken))!.CurrentRevision);
    }

    private static CaseInput Input(params string[] news)
    {
        var customer = new ScreenedSubject(SubjectRole.Customer, null, [Name], Gender.Male, null, ["TW"], null, null, null, null, [], []);
        var profile = new SourceProfile("DJ:1", Gender.Male, [Name], [], ["TW"], [], [new("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);
        return new(customer, [new(Name, "1", null, false)], new Dictionary<string, SourceProfile> { ["1"] = profile },
            new Dictionary<string, IReadOnlyList<NewsItem>> { ["1"] = [.. news.Select(t => new NewsItem("1", null, "", null, new PartialDate(2026, 5, 20), t))] }, []);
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
            }, new(embedding ?? new SecondLookTests.Embedding(_ => 1f), followUp, (e, _) => failure?.Invoke(e)));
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
