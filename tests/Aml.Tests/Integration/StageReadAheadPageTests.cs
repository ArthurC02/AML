using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Codes;
using Aml.Core.Pages;
using Aml.Core.Ports;
using Aml.Core.Screening;
using Aml.Infra.Models;
using Aml.Infra.Persistence.Repositories;
using Aml.Services;

namespace Aml.Tests.Integration;

/// <summary>
/// A received page's language-model calls awaited before its pure reading (PageService, BudgetedStageReader.ReadAheadAsync,
/// watchlist-and-adverse-information.md#three-readers): the stored page and the calls are those of the same model read
/// synchronously inside the reading, and the news models run once for both passes.
/// </summary>
public sealed class StageReadAheadPageTests : ServiceTestBase
{
    private const string Url = "https://news.example.test/a/9";
    private const string Text = "被告張文華（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。";

    private readonly PageStore _pages;

    public StageReadAheadPageTests() => _pages = new PageStore(_db);

    private PageService Pages(TimeProvider clock, INewsModel? newsModel,
        Func<string, Func<Task<StageAnswer?>>, CancellationToken, Task<StageAnswer?>>? observeStageCall, params IStageReader[] stageReaders) =>
        new(_pages, (url, _) => Task.FromResult(new PageFetch(url.AbsoluteUri, "text/html", null, null, Text)), clock, newsModel, stageReaders,
            observeStageCall: observeStageCall);

    private static async Task<PageRecord> Fetch(PageService pages, bool lastAttempt, CancellationToken ct, string url = Url)
    {
        var (queued, _) = await pages.SubmitAsync(url, ct);
        await pages.FetchAsync(new PageJob(queued.PageId, url), queued.JobId!, lastAttempt, () => Task.CompletedTask, ct);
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
        Assert.Equal(JsonSerializer.Serialize(inline.Persons, CaseJson.Options).Replace(inline.PageId, page.PageId, StringComparison.Ordinal),
            JsonSerializer.Serialize(page.Persons, CaseJson.Options));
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

    [Fact]
    public async Task A_missing_answer_with_attempts_left_is_retried()
    {
        var ct = TestContext.Current.CancellationToken;
        var calls = new Calls();
        var pages = Pages(new ManualTimeProvider(T0), null, null, new Classifier(), Llm("N", calls, ahead: true));
        await Assert.ThrowsAsync<StageAnswerMissingException>(() => Fetch(pages, lastAttempt: false, ct));
        Assert.Equal(PageStatus.Pending, (await pages.GetAsync(PageUrl.PageId(Url), ct))!.Status);
        Assert.Equal((0, 1), (calls.Sync.Count, calls.Awaited.Count));
    }

    /// <summary>A caller's cancellation during the first call: no further call starts, OperationCanceledException, the page stays PENDING.</summary>
    [Fact]
    public async Task A_cancellation_during_a_call_starts_no_further_call_and_stores_nothing()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var server = new HeldServer(cts);
        using var http = new HttpClient(server) { BaseAddress = new Uri("http://ollama.test:11434") };
        var ollama = new OllamaStageReader(http, "gemma4");
        var pages = Pages(TimeProvider.System, null, null, new BudgetedStageReader("llm", ollama.Read, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90), ollama.ReadAsync));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Fetch(pages, lastAttempt: true, cts.Token));

        Assert.Equal(1, server.Calls);
        Assert.Equal(PageStatus.Pending, (await pages.GetAsync(PageUrl.PageId(Url), TestContext.Current.CancellationToken))!.Status);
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
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs) =>
            [.. pairs.Select(_ => (IReadOnlyDictionary<string, float>)new Dictionary<string, float>())];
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
