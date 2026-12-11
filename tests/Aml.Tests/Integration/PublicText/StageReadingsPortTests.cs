using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.PartiesAndLists;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.PublicTextReading;

namespace Aml.Tests.Integration.PublicText;

/// <summary>
/// CaseService takes a Case's stage readings through its port (INewsStageReadings), awaited before one pure analysis
/// (pipeline-api-and-batch.md, platform-contract.md): the stored analysis is the one those readings give, no stage reader is
/// asked, a missing model answer holds the analysis back, a Case without a request does not call the port, and a cancellation
/// while the port is awaited writes nothing and stops the news models' warm-up.
/// </summary>
public sealed class StageReadingsPortTests : ServiceTestBase
{
    // Only ends a hang: the order of events is set by the test's gates. Long, as the warm-up is a task on the thread pool,
    // which a loaded machine can leave unstarted for seconds.
    private static readonly TimeSpan Bound = TimeSpan.FromMinutes(1);
    // The analysis date the services give at T0 (2026-11-04T00:00Z): the bank's local date, 08:00 in Taipei.
    private static readonly DateOnly AsOf = new(2026, 11, 4);

    // GC-02: one Profile with attached news and an ADVERSE_MEDIA condition.
    private static CaseInput Input() => TxtCaseReader.ReadFiles(GoldenCaseFiles.Read("GC-02"));

    private sealed class Model(string name, LegalStage? stage) : IStageReader
    {
        public int Calls { get; private set; }
        public string Name => name;
        public StageAnswer? Read(string text, IReadOnlyList<string> names)
        {
            Calls++;
            return stage is { } s ? new(s) : null;
        }
    }

    private sealed class Port(Func<IReadOnlyList<NewsStageRequest>, CancellationToken, Task<IReadOnlyDictionary<string, NewsReading>>> read) : INewsStageReadings
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyDictionary<string, NewsReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct)
        {
            Calls++;
            return read(requests, ct);
        }
    }

    private static Port Prepared(params IStageReader[] readers) => new((requests, _) => Task.FromResult<IReadOnlyDictionary<string, NewsReading>>(
        requests.ToDictionary(r => r.ReadingKey, r => new NewsReading(NewsStageReading.Read(r.Texts, r.Names, readers)!))));

    private static Dictionary<string, NewsStageReading> Stages(IReadOnlyDictionary<string, NewsReading> readings) => readings.ToDictionary(r => r.Key, r => r.Value.Stage!);

    private CaseService Service(INewsStageReadings port, IStageReader? reader = null, INewsModel? newsModel = null) =>
        new(_cases, new ManualTimeProvider(T0), TestDates.Taipei, "test", newsModel: newsModel, stageReaders: reader is null ? null : [reader], stageReadings: port);

    [Fact]
    public async Task The_stored_analysis_is_the_one_the_port_s_readings_give_and_no_stage_reader_is_asked()
    {
        var ct = TestContext.Current.CancellationToken;
        var input = Input();
        var port = Prepared(new Model(StageReaderNames.Classifier, LegalStage.Indicted), new Model(StageReaderNames.LanguageModel, LegalStage.Indicted));
        var configured = new Model(StageReaderNames.Classifier, LegalStage.Convicted);

        await Service(port, configured).CreateAsync("s-port", "e-port", input, ct, caseId: "c-port");

        var expected = CaseAnalyzer.Analyze(input, AsOf, Stages(await port.ReadAsync(CaseAnalyzer.StageReadingRequests(input), AsOf, ct)));
        var stored = (await _cases.GetAnalysisAsync("c-port", 1, ct))!.Result;
        Assert.Equal(JsonSerializer.Serialize(expected, CaseJson.Options), JsonSerializer.Serialize(stored, CaseJson.Options));
        Assert.Equal((0, 2), (configured.Calls, port.Calls));
    }

    [Fact]
    public async Task The_in_process_port_stores_what_a_port_giving_the_readers_readings_stores()
    {
        var ct = TestContext.Current.CancellationToken;
        IStageReader[] Readers() => [new Model(StageReaderNames.Classifier, LegalStage.Indicted), new Model(StageReaderNames.LanguageModel, LegalStage.Convicted)];

        await new CaseService(_cases, new ManualTimeProvider(T0), TestDates.Taipei, "test", stageReaders: Readers()).CreateAsync("s-inproc", "e-inproc", Input(), ct, caseId: "c-inproc");
        await Service(Prepared(Readers())).CreateAsync("s-fake", "e-fake", Input(), ct, caseId: "c-fake");

        var (inProcess, fake) = ((await _cases.GetAnalysisAsync("c-inproc", 1, ct))!, (await _cases.GetAnalysisAsync("c-fake", 1, ct))!);
        Assert.Equal(JsonSerializer.Serialize(fake.Result, CaseJson.Options), JsonSerializer.Serialize(inProcess.Result, CaseJson.Options));
        Assert.Equal(JsonSerializer.Serialize(fake.Explanation, CaseJson.Options), JsonSerializer.Serialize(inProcess.Explanation, CaseJson.Options));
        Assert.Contains(inProcess.Result.Hits, h => h.Conditions.Any(c => c.StageReaders is { Count: > 0 }));
    }

    // Counts each question to the news model by text; tags nothing.
    private sealed class CountingNewsModel : INewsModel
    {
        public System.Collections.Concurrent.ConcurrentDictionary<string, int> Tagged { get; } = new(StringComparer.Ordinal);
        public string Version => "test";
        public IReadOnlyList<TaggedSpan> Tag(string text)
        {
            Tagged.AddOrUpdate(text, 1, (_, n) => n + 1);
            return [];
        }
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) => [];
    }

    // Two Sanction-only Profiles (no adverse category, no adverse-news flag) with the same two attached items: no
    // stage-reading request, and each text is read for both hits' digests.
    private static CaseInput SanctionOnly()
    {
        static NewsItem Item(string id, string text) => new(id, null, "標題", "某報", new PartialDate(2026, 5, 20), text);
        static IReadOnlyList<NewsItem> Items(string id) => [Item(id, "張文華遭列入制裁名單。"), Item(id, "檢方今日起訴張文華。")];
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], null, null, ["TW"], null, null, null, null, [], []);
        var profile = new SourceProfile("DJ:1", null, ["張文華"], [], ["TW"], [], [new SourceCategory("Sanctions Lists", "")], [], [], [],
            new("OFAC", "SDN List", "Active", null), [], []);
        return new(subject, [new("張文華", "1", null, false), new("張文華", "2", null, false)],
            new Dictionary<string, SourceProfile> { ["1"] = profile, ["2"] = profile with { ProfileKey = "DJ:2" } },
            new Dictionary<string, IReadOnlyList<NewsItem>> { ["1"] = Items("1"), ["2"] = Items("2") }, []);
    }

    [Theory]
    [InlineData("in-process")]
    [InlineData("port")]
    public async Task Each_attached_text_is_given_to_the_news_model_once_per_analysis_without_a_request(string readings)
    {
        var ct = TestContext.Current.CancellationToken;
        var news = new CountingNewsModel();
        var llm = new BudgetedStageReader(StageReaderNames.LanguageModel, (_, _, _) => new(LegalStage.Indicted), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90),
            (_, _, _, _) => Task.FromResult<StageAnswer?>(new(LegalStage.Indicted)));
        var port = readings == "port" ? new Port((_, _) => throw new InvalidOperationException("not called")) : null;
        var input = SanctionOnly();
        Assert.Empty(CaseAnalyzer.StageReadingRequests(input));

        await new CaseService(_cases, new ManualTimeProvider(T0), TestDates.Taipei, "test", newsModel: news, stageReaders: [llm], stageReadings: port)
            .CreateAsync("s-" + readings, "e-" + readings, input, ct, caseId: "c-" + readings);

        Assert.Equal(2, news.Tagged.Count);
        Assert.All(news.Tagged.Values, n => Assert.Equal(1, n));
    }

    [Fact]
    public async Task A_reading_with_a_missing_model_answer_is_not_written_when_the_caller_retries()
    {
        var ct = TestContext.Current.CancellationToken;
        var port = Prepared(new Model(StageReaderNames.LanguageModel, null));

        await Assert.ThrowsAsync<StageAnswerMissingException>(() =>
            Service(port).CreateAsync("s-missing", "e-missing", Input(), ct, caseId: "c-missing", writeIfStageAnswerMissing: false));

        Assert.Equal(0, (await _cases.GetAsync("c-missing", ct))!.CurrentRevision);
    }

    [Fact]
    public async Task A_Case_without_a_request_does_not_call_the_port()
    {
        var ct = TestContext.Current.CancellationToken;
        var port = new Port((_, _) => throw new InvalidOperationException("not called"));
        var input = Input() with { NewsByProfileId = new Dictionary<string, IReadOnlyList<NewsItem>>() };

        var created = await Service(port).CreateAsync("s-none", "e-none", input, ct, caseId: "c-none");

        Assert.Equal((1, 0), (created.CurrentRevision, port.Calls));
    }

    // Tags nothing; runs onTag inside Tag, counting the calls in progress.
    private sealed class NewsModel(Action onTag) : INewsModel
    {
        private int _active;
        public int Tagged;
        public int Active => Volatile.Read(ref _active);
        public string Version => "test";

        public IReadOnlyList<TaggedSpan> Tag(string text)
        {
            Interlocked.Increment(ref _active);
            try
            {
                Interlocked.Increment(ref Tagged);
                onTag();
                return [];
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }

        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) => [];
    }

    [Fact]
    public async Task A_cancellation_while_the_port_is_awaited_writes_nothing_and_ends_the_warm_up_first()
    {
        var ct = TestContext.Current.CancellationToken;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var (inTag, release) = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        var model = new NewsModel(() =>
        {
            inTag.TrySetResult();
            release.Task.Wait(ct);
        });
        // The platform's answer, completed by the test: without RunContinuationsAsynchronously, the service's await of it
        // resumes on the test's thread and runs until its next wait.
        var answer = new TaskCompletionSource<IReadOnlyDictionary<string, NewsReading>>();
        var port = new Port((_, _) => answer.Task);

        var create = Service(port, newsModel: model).CreateAsync("s-cancel", "e-cancel", Input(), cts.Token, caseId: "c-cancel");
        await inTag.Task.WaitAsync(Bound, ct);
        await cts.CancelAsync();
        answer.TrySetCanceled(cts.Token);

        // The news model's call is still blocked: the cancelled analysis waits for its warm-up and does not end before it.
        Assert.Equal((false, 1), (create.IsCompleted, model.Active));
        release.TrySetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => create);
        Assert.Equal((0, 1, 1), (model.Active, model.Tagged, port.Calls));
        Assert.Equal(0, (await _cases.GetAsync("c-cancel", ct))!.CurrentRevision);
    }
}
