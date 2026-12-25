using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Hosting.PublicTextReading;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Ollama;
using Aml.Services.Cases;
using Aml.Services.PublicTextReading.Stages;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseService))]
public class StageReadAheadCaseBudgetTests : ServiceTestBase
{
    private sealed class Classifier : IStageReader
    {
        public string Name => "classifier";
        public StageAnswer? Read(string text, IReadOnlyList<string> names) => new(LegalStage.Indicted);
    }

    private sealed class Capturing : ILogger
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }

    private static CaseInput Input()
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
            NewsByProfileId = ids.ToDictionary(i => i, i => (IReadOnlyList<NewsItem>)[.. news.Select(n => n with { ProfileId = i })]),
        };
    }

    private static Func<string, IReadOnlyList<string>, TimeSpan, StageAnswer?> Slow(bool answers, ManualTimeProvider clock, List<string> calls) => (text, names, limit) =>
    {
        calls.Add($"{text.Length}:{string.Join('/', names)}:{limit.TotalSeconds}");
        clock.Advance(limit);
        return answers ? new(LegalStage.Convicted) : throw new TimeoutException("late");
    };

    private async Task<(string Result, List<string> Calls, List<string> Log)> Run(bool answers, bool ahead)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var (calls, log) = (new List<string>(), new Capturing());
        var read = Slow(answers, clock, calls);
        var llm = new BudgetedStageReader("llm", read, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90),
            ahead ? (t, n, limit, _) => Task.FromResult(read(t, n, limit)) : null);
        var service = new CaseService(_cases, clock, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs), stageReaders: [new Classifier(), llm],
            observeStageReader: r => new LoggingStageReader(r, log, clock), observeStageCall: LoggingStageReader.ObserveCalls(log, clock));
        var key = $"{answers}-{ahead}";
        await service.CreateAsync("s-" + key, new TriggerEventId("e-" + key), Input(), ct, caseId: new CaseId("c-" + key));
        return (JsonSerializer.Serialize((await _cases.GetAnalysisAsync(new CaseId("c-" + key), 1, ct))!.Result, AmlJson.Options), calls, log.Messages);
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 1)]
    public async Task Answers_read_ahead_give_the_analysis_the_calls_and_the_warnings_of_the_model_read_inline(bool answers, int noAnswer)
    {
        var inline = await Run(answers, ahead: false);
        var readAhead = await Run(answers, ahead: true);

        Assert.Equal(["60", "30"], readAhead.Calls.Select(c => c.Split(':')[^1]));
        Assert.Equal(inline.Calls, readAhead.Calls);
        Assert.Equal(inline.Log, readAhead.Log);
        Assert.Equal(inline.Result, readAhead.Result);
        var hits = JsonSerializer.Deserialize<CaseAnalysis>(readAhead.Result, AmlJson.Options)!.Hits;
        Assert.Equal(noAnswer, hits.Count(h => h.Conditions.Any(c => c.ReasonCodes.Contains(StageVote.ReaderNoAnswer))));
    }

    [Fact]
    public async Task A_cancellation_during_a_call_starts_no_further_call_and_writes_nothing()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var server = new HeldServer(cts);
        using var http = new HttpClient(server) { BaseAddress = new Uri("http://ollama.test:11434") };
        var ollama = new OllamaStageReader(http, "gemma4");
        var llm = new BudgetedStageReader("llm", ollama.Read, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90), ollama.ReadAsync);
        var service = new CaseService(_cases, TimeProvider.System, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs), stageReaders: [llm]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.CreateAsync("s-cancel", new TriggerEventId("e-cancel"), Input(), cts.Token, caseId: new CaseId("c-cancel")));

        Assert.Equal(1, server.Calls);
        Assert.Equal(0, (await _cases.GetAsync(new CaseId("c-cancel"), TestContext.Current.CancellationToken))!.CurrentRevision);
    }
}
