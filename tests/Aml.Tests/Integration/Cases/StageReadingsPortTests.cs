using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// CaseService takes a Case's stage readings through its port (INewsStageReadings), awaited before one pure analysis
/// (pipeline-api-and-batch.md, platform-contract.md): the stored analysis is the one those readings give, no stage reader is
/// asked, the in-process port stores what a port giving the readers' readings stores, each attached text reaches the news
/// model once per analysis, and a Case without a request does not call the port.
/// </summary>
[Integration(typeof(CaseService))]
public sealed class StageReadingsPortTests : ServiceTestBase
{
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
        new(_cases, new ManualTimeProvider(T0), TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs), newsModel: newsModel, stageReaders: reader is null ? null : [reader], stageReadings: port);

    [Fact]
    public async Task The_stored_analysis_is_the_one_the_port_s_readings_give_and_no_stage_reader_is_asked()
    {
        var ct = TestContext.Current.CancellationToken;
        var input = Input();
        var port = Prepared(new Model(StageReaderNames.Classifier, LegalStage.Indicted), new Model(StageReaderNames.LanguageModel, LegalStage.Indicted));
        var configured = new Model(StageReaderNames.Classifier, LegalStage.Convicted);

        await Service(port, configured).CreateAsync("s-port", new TriggerEventId("e-port"), input, ct, caseId: new CaseId("c-port"));

        var expected = CaseAnalyzer.Analyze(input, AsOf, Stages(await port.ReadAsync(CaseAnalyzer.StageReadingRequests(input), AsOf, ct)));
        var stored = (await _cases.GetAnalysisAsync(new CaseId("c-port"), 1, ct))!.Result;
        Assert.Equal(JsonSerializer.Serialize(expected, AmlJson.Options), JsonSerializer.Serialize(stored, AmlJson.Options));
        Assert.Equal((0, 2), (configured.Calls, port.Calls));
    }

    [Fact]
    public async Task The_in_process_port_stores_what_a_port_giving_the_readers_readings_stores()
    {
        var ct = TestContext.Current.CancellationToken;
        IStageReader[] Readers() => [new Model(StageReaderNames.Classifier, LegalStage.Indicted), new Model(StageReaderNames.LanguageModel, LegalStage.Convicted)];

        await new CaseService(_cases, new ManualTimeProvider(T0), TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs), stageReaders: Readers()).CreateAsync("s-inproc", new TriggerEventId("e-inproc"), Input(), ct, caseId: new CaseId("c-inproc"));
        await Service(Prepared(Readers())).CreateAsync("s-fake", new TriggerEventId("e-fake"), Input(), ct, caseId: new CaseId("c-fake"));

        var (inProcess, fake) = ((await _cases.GetAnalysisAsync(new CaseId("c-inproc"), 1, ct))!, (await _cases.GetAnalysisAsync(new CaseId("c-fake"), 1, ct))!);
        Assert.Equal(JsonSerializer.Serialize(fake.Result, AmlJson.Options), JsonSerializer.Serialize(inProcess.Result, AmlJson.Options));
        Assert.Equal(JsonSerializer.Serialize(fake.Explanation, AmlJson.Options), JsonSerializer.Serialize(inProcess.Explanation, AmlJson.Options));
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
        static NewsItem Item(string id, string text) => new(new(id), null, "標題", "某報", new PartialDate(2026, 5, 20), text);
        static IReadOnlyList<NewsItem> Items(string id) => [Item(id, "張文華遭列入制裁名單。"), Item(id, "檢方今日起訴張文華。")];
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], null, null, ["TW"], null, null, null, null, [], []);
        var profile = new SourceProfile(ProfileKey.Of("DJ:1"), null, ["張文華"], [], ["TW"], [], [new SourceCategory("Sanctions Lists", "")], [], [], [],
            new("OFAC", "SDN List", "Active", null), [], []);
        return new(subject, [new("張文華", new("1"), null, false), new("張文華", new("2"), null, false)],
            new Dictionary<ProfileId, SourceProfile> { [new("1")] = profile, [new("2")] = profile with { ProfileKey = ProfileKey.Of("DJ:2") } },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>> { [new("1")] = Items("1"), [new("2")] = Items("2") }, []);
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

        await new CaseService(_cases, new ManualTimeProvider(T0), TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs), newsModel: news, stageReaders: [llm], stageReadings: port)
            .CreateAsync("s-" + readings, new TriggerEventId("e-" + readings), input, ct, caseId: new CaseId("c-" + readings));

        Assert.Equal(2, news.Tagged.Count);
        Assert.All(news.Tagged.Values, n => Assert.Equal(1, n));
    }

    [Fact]
    public async Task A_Case_without_a_request_does_not_call_the_port()
    {
        var ct = TestContext.Current.CancellationToken;
        var port = new Port((_, _) => throw new InvalidOperationException("not called"));
        var input = Input() with { NewsByProfileId = new Dictionary<ProfileId, IReadOnlyList<NewsItem>>() };

        var created = await Service(port).CreateAsync("s-none", new TriggerEventId("e-none"), input, ct, caseId: new CaseId("c-none"));

        Assert.Equal((1, 0), (created.CurrentRevision, port.Calls));
    }
}
