using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.PartiesAndLists;
using Aml.Core.PublicTextReading.Stages;
using Aml.Hosting;
using Aml.Infra.Models;
using Aml.Infra.Txt;
using Aml.Services;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Integration.Screening;

/// <summary>
/// A Case's language-model calls awaited before its pure analysis (CaseService, BudgetedStageReader.ReadAheadSessionAsync,
/// watchlist-and-adverse-information.md#three-readers): the stored analysis, the calls and the host's warnings are those of
/// the same model read synchronously inside the analysis.
/// </summary>
public class StageReadAheadCaseTests : ServiceTestBase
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

    // GC-02 with the news saying the Profile person was indicted: no news, one hit, three hits (three Profile ids), or one
    // hit with two news items.
    private static CaseInput Input(string shape)
    {
        var files = GoldenCaseFiles.Read("GC-02");
        const string News = "新聞資訊_90000021.txt";
        files[News] = files[News].Replace("檢方已分案偵辦。", "檢方已起訴林美玲。", StringComparison.Ordinal);
        var one = TxtCaseReader.ReadFiles(files);
        var (id, news) = Assert.Single(one.NewsByProfileId);
        if (shape == "one") return one;
        if (shape == "items")
            return one with { NewsByProfileId = new Dictionary<string, IReadOnlyList<NewsItem>> { [id] = [.. news, news[0] with { Text = news[0].Text + "\n另案亦遭起訴。" }] } };
        string[] ids = [id, id + "1", id + "2"];
        return one with
        {
            Rows = [.. one.Rows.Where(r => r.ProfileId != id), .. ids.SelectMany(i => one.Rows.Where(r => r.ProfileId == id).Select(r => r with { ProfileId = i }))],
            Profiles = ids.ToDictionary(i => i, i => one.Profiles[id] with { ProfileKey = Core.PartiesAndLists.Retrieval.ProfileKeys.Prefix + i }),
            NewsByProfileId = shape == "none" ? new Dictionary<string, IReadOnlyList<NewsItem>>()
                : ids.ToDictionary(i => i, i => (IReadOnlyList<NewsItem>)[.. news.Select(n => n with { ProfileId = i })]),
        };
    }

    // One scripted model, the call's limit noted: C answers CONVICTED, N no answer, E an HTTP error, U an unreadable reply,
    // T takes its whole limit and times out, S takes its whole limit and answers. The script repeats.
    private static Func<string, IReadOnlyList<string>, TimeSpan, StageAnswer?> Script(string script, ManualTimeProvider clock, List<string> calls) => (text, names, limit) =>
    {
        var step = script.Split(',')[calls.Count % script.Split(',').Length];
        calls.Add($"{text.Length}:{string.Join('/', names)}:{limit.TotalSeconds}");
        if (step is "T" or "S") clock.Advance(limit);
        return step switch
        {
            "C" or "S" => new(LegalStage.Convicted),
            "N" => null,
            "E" => throw new HttpRequestException("refused"),
            "U" => throw new InvalidDataException("unreadable"),
            _ => throw new TimeoutException("late"),
        };
    };

    private async Task<(string Result, List<string> Calls, List<string> Log)> Run(string shape, string script, bool ahead)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var (calls, log) = (new List<string>(), new Capturing());
        var read = Script(script, clock, calls);
        var llm = new BudgetedStageReader("llm", read, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90),
            ahead ? (t, n, limit, _) => Task.FromResult(read(t, n, limit)) : null);
        var service = new CaseService(_cases, clock, TestDates.Taipei, "test", stageReaders: [new Classifier(), llm],
            observeStageReader: r => new LoggingStageReader(r, log, clock), observeStageCall: LoggingStageReader.ObserveCalls(log, clock));
        var key = $"{shape}-{script}-{ahead}";
        await service.CreateAsync("s-" + key, "e-" + key, Input(shape), ct, caseId: "c-" + key);
        return (JsonSerializer.Serialize((await _cases.GetAnalysisAsync("c-" + key, 1, ct))!.Result, CaseJson.Options), calls, log.Messages);
    }

    /// <param name="limits">Each call's limit in seconds, in order (timeout 60 s, budget 90 s).</param>
    /// <param name="noAnswer">How many hits carry STAGE_READER_NO_ANSWER.</param>
    [Theory]
    [InlineData("none", "C", "", 0)]
    [InlineData("one", "C", "60", 0)]
    [InlineData("three", "C", "60,60,60", 0)]
    [InlineData("items", "C", "60,60", 0)]
    [InlineData("three", "C,N,C", "60,60,60", 1)]
    [InlineData("three", "E,U,C", "60,60,60", 2)]
    [InlineData("three", "T", "60,30", 3)] // the third is not asked: less than 2 s is left of the budget
    [InlineData("three", "S", "60,30", 1)]
    public async Task Answers_read_ahead_give_the_analysis_the_calls_and_the_warnings_of_the_model_read_inline(string shape, string script, string limits, int noAnswer)
    {
        var inline = await Run(shape, script, ahead: false);
        var readAhead = await Run(shape, script, ahead: true);

        Assert.Equal(limits, string.Join(',', readAhead.Calls.Select(c => c.Split(':')[^1])));
        Assert.Equal(inline.Calls, readAhead.Calls); // once per question, in the same order
        Assert.Equal(inline.Log, readAhead.Log);
        Assert.Equal(inline.Result, readAhead.Result);
        var hits = JsonSerializer.Deserialize<CaseAnalysis>(readAhead.Result, CaseJson.Options)!.Hits;
        Assert.Equal(noAnswer, hits.Count(h => h.Conditions.Any(c => c.ReasonCodes.Contains(StageVote.ReaderNoAnswer))));
    }

    /// <summary>A caller's cancellation during the first call: no further call starts, and the analysis ends as a cancelled
    /// one always has, with an OperationCanceledException and nothing written.</summary>
    [Fact]
    public async Task A_cancellation_during_a_call_starts_no_further_call_and_writes_nothing()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var server = new HeldServer(cts);
        using var http = new HttpClient(server) { BaseAddress = new Uri("http://ollama.test:11434") };
        var ollama = new OllamaStageReader(http, "gemma4");
        var llm = new BudgetedStageReader("llm", ollama.Read, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90), ollama.ReadAsync);
        var service = new CaseService(_cases, TimeProvider.System, TestDates.Taipei, "test", stageReaders: [llm]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.CreateAsync("s-cancel", "e-cancel", Input("three"), cts.Token, caseId: "c-cancel"));

        Assert.Equal(1, server.Calls);
        Assert.Equal(0, (await _cases.GetAsync("c-cancel", TestContext.Current.CancellationToken))!.CurrentRevision);
    }

    // Cancels the caller on its first call, then waits for the cancellation to reach it.
    private sealed class HeldServer(CancellationTokenSource caller) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            await caller.CancelAsync();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("not reached");
        }
    }
}
