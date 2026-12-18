using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Ollama;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.PublicTextReading;
using Aml.Services.PublicTextReading.Pages;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// A received page's language-model calls awaited before its pure reading (LocalPages,
/// BudgetedStageReader.ReadAheadSessionAsync, watchlist-and-adverse-information.md#three-readers): a missing answer
/// with attempts left is retried, and a cancellation during a call starts no further call and stores nothing.
/// </summary>
[Architecture(typeof(BudgetedStageReader))]
public sealed class StageReadAheadPageRetryTests : ServiceTestBase
{
    private const string Url = "https://news.example.test/a/9";
    private const string Text = "被告張文華（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。";

    private readonly PageStore _pages;

    public StageReadAheadPageRetryTests() => _pages = new PageStore(_db);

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

    [Fact]
    public async Task A_missing_answer_with_attempts_left_is_retried()
    {
        var ct = TestContext.Current.CancellationToken;
        var calls = new Calls();
        var pages = Pages(new ManualTimeProvider(T0), null, null, new Classifier(), Llm("N", calls, ahead: true));
        await Assert.ThrowsAsync<StageAnswerMissingException>(() => Fetch(pages, lastAttempt: false, ct));
        Assert.Equal(PageStatus.Pending, (await pages.GetAsync(PageId.Of(Url), ct))!.Status);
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
        Assert.Equal(PageStatus.Pending, (await pages.GetAsync(PageId.Of(Url), TestContext.Current.CancellationToken))!.Status);
    }

    private sealed class Classifier : IStageReader
    {
        public string Name => "classifier";
        public StageAnswer? Read(string text, IReadOnlyList<string> names) => new(LegalStage.Indicted);
    }
}
