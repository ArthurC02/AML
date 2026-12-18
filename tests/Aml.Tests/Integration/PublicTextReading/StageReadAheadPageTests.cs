using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.PublicTextReading;
using Aml.Services.PublicTextReading.Pages;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Integration.PublicTextReading;

/// <summary>
/// A received page's language-model calls awaited before its pure reading (LocalPages, BudgetedStageReader.ReadAheadSessionAsync,
/// watchlist-and-adverse-information.md#three-readers): the stored page and the calls are those of the same model read
/// synchronously inside the reading, and the news models run once for both passes. The awaited second look as the source
/// condition reads it: Integration/Cases/StageReadAheadPageConditionTests.
/// </summary>
[Integration(typeof(BudgetedStageReader))]
public sealed class StageReadAheadPageTests : ServiceTestBase
{
    private const string Url = "https://news.example.test/a/9";
    private const string Text = "被告張文華（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。";

    private readonly PageStore _pages;

    public StageReadAheadPageTests() => _pages = new PageStore(_db);

    private LocalPages Pages(TimeProvider clock, INewsModel? newsModel,
        StageCallObserver? observeStageCall, params IStageReader[] stageReaders) =>
        new(_pages, (url, _) => Task.FromResult(new PageFetch(url.AbsoluteUri, "text/html", null, null, Text)), clock, newsModel, stageReaders,
            observeStageCall: observeStageCall);

    private static async Task<PageRecord> Fetch(LocalPages pages, bool lastAttempt, CancellationToken ct, string url = Url)
    {
        var queued = await pages.SubmittedPageAsync(url, transient: false, ct);
        await pages.FetchAsync(new PageJob(queued.PageId, url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt, () => Task.CompletedTask, ct);
        return (await pages.GetAsync(queued.PageId, ct))!;
    }

    // Each call of the model, by how it was made: synchronously inside the reading, or awaited before it.
    private sealed class Calls
    {
        public List<string> Sync { get; } = [];
        public List<string> Awaited { get; } = [];
    }

    // C answers CONVICTED, N gives no answer; each call noted with its limit. ahead: the model can also be awaited.
    private static BudgetedStageReader Llm(string step, Calls calls, bool ahead)
    {
        StageAnswer? Answer(List<string> made, string text, IReadOnlyList<string> names, TimeSpan limit)
        {
            made.Add($"{text.Length}:{string.Join('/', names)}:{limit.TotalSeconds}");
            return step == "C" ? new(LegalStage.Convicted) : null;
        }
        return new BudgetedStageReader("llm", (t, n, limit) => Answer(calls.Sync, t, n, limit), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90),
            ahead ? (t, n, limit, _) => Task.FromResult(Answer(calls.Awaited, t, n, limit)) : null);
    }

    [Theory]
    [InlineData("C", "UNKNOWN", "STAGE_READERS_DISAGREE")]
    [InlineData("N", "UNKNOWN", "STAGE_READER_NO_ANSWER")]
    public async Task A_page_read_ahead_stores_the_reading_and_makes_the_calls_of_the_model_read_inline(string step, string stage, string code)
    {
        var ct = TestContext.Current.CancellationToken;
        var (inlineCalls, aheadCalls) = (new Calls(), new Calls());

        var inline = await Fetch(Pages(new ManualTimeProvider(T0), null, null, new Classifier(), Llm(step, inlineCalls, ahead: false)), true, ct, Url + "0");
        var page = await Fetch(Pages(new ManualTimeProvider(T0), null, null, new Classifier(), Llm(step, aheadCalls, ahead: true)), true, ct);

        // The two pages differ only in their ids (two URLs, one text).
        Assert.Equal(JsonSerializer.Serialize(inline.Persons, AmlJson.Options).Replace(inline.PageId.ToString(), page.PageId.ToString(), StringComparison.Ordinal),
            JsonSerializer.Serialize(page.Persons, AmlJson.Options));
        // The page read ahead awaits every call and makes none inside the reading; the inline one the reverse.
        Assert.Equal((0, 1), (aheadCalls.Sync.Count, aheadCalls.Awaited.Count));
        Assert.Equal((1, 0), (inlineCalls.Sync.Count, inlineCalls.Awaited.Count));
        Assert.Equal(inlineCalls.Sync, aheadCalls.Awaited);
        Assert.Equal("60", aheadCalls.Awaited[0].Split(':')[^1]); // one person, asked once
        var person = Assert.Single(page.Persons!);
        Assert.Equal((stage, code), (EnumCodes.Code(person.Stage), Assert.Single(person.StageReasonCodes)));
    }

    [Fact]
    public async Task Each_awaited_call_is_wrapped_by_the_host_s_observer()
    {
        var ct = TestContext.Current.CancellationToken;
        var (calls, observed) = (new Calls(), new List<string>());
        Task<StageAnswer?> Observe(string name, Func<Task<StageAnswer?>> call, CancellationToken token)
        {
            observed.Add(name);
            return call();
        }

        await Fetch(Pages(new ManualTimeProvider(T0), null, Observe, new Classifier(), Llm("C", calls, ahead: true)), true, ct);

        Assert.Equal(["llm"], observed);
        Assert.Equal((0, 1), (calls.Sync.Count, calls.Awaited.Count));
    }

    [Fact]
    public async Task The_news_models_run_once_for_both_passes()
    {
        var ct = TestContext.Current.CancellationToken;
        var model = new CountingModel();

        var page = await Fetch(Pages(new ManualTimeProvider(T0), model, null, new Classifier(), Llm("C", new Calls(), ahead: true)), true, ct);

        Assert.Equal(PageStatus.Read, page.Status);
        Assert.Equal(1, model.Tags);
    }

    private sealed class Classifier : IStageReader
    {
        public string Name => "classifier";
        public StageAnswer? Read(string text, IReadOnlyList<string> names) => new(LegalStage.Indicted);
    }

    private sealed class CountingModel : INewsModel
    {
        public int Tags { get; private set; }
        public string Version => "test";
        public IReadOnlyList<TaggedSpan> Tag(string text)
        {
            Tags++;
            return [];
        }
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) =>
            [.. pairs.Select(_ => (IReadOnlyDictionary<string, float>)new Dictionary<string, float>())];
    }
}
