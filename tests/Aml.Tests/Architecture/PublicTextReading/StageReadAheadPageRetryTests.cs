using Aml.Core.PublicTextReading.Pages;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Ollama;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.PublicTextReading.Pages;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(BudgetedStageReader))]
public sealed class StageReadAheadPageRetryTests : ServiceTestBase
{
    private const string Url = "https://news.example.test/a/9";
    private const string Text = "被告張文華（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。";

    private readonly PageStore _pages;

    public StageReadAheadPageRetryTests() => _pages = new PageStore(_db);

    private LocalPages Pages(TimeProvider clock, params IStageReader[] stageReaders) =>
        new(_pages, (url, _) => Task.FromResult(new PageFetch(url.AbsoluteUri, "text/html", null, null, Text)), clock, null, stageReaders);

    private static async Task Fetch(LocalPages pages, bool lastAttempt, CancellationToken ct)
    {
        var queued = await pages.SubmittedPageAsync(Url, transient: false, ct);
        await pages.FetchAsync(new PageJob(queued.PageId, Url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt, () => Task.CompletedTask, ct);
    }

    [Fact]
    public async Task A_missing_answer_with_attempts_left_is_retried()
    {
        var ct = TestContext.Current.CancellationToken;
        var (inline, awaited) = (0, 0);
        var llm = new BudgetedStageReader("llm", (_, _, _) => { inline++; return null; }, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90),
            (_, _, _, _) => { awaited++; return Task.FromResult<StageAnswer?>(null); });
        var pages = Pages(new ManualTimeProvider(T0), new Classifier(), llm);
        await Assert.ThrowsAsync<StageAnswerMissingException>(() => Fetch(pages, lastAttempt: false, ct));
        Assert.Equal(PageStatus.Pending, (await pages.GetAsync(PageId.Of(Url), ct))!.Status);
        Assert.Equal((0, 1), (inline, awaited));
    }

    [Fact]
    public async Task A_cancellation_during_a_call_starts_no_further_call_and_stores_nothing()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var server = new HeldServer(cts);
        using var http = new HttpClient(server) { BaseAddress = new Uri("http://ollama.test:11434") };
        var ollama = new OllamaStageReader(http, "gemma4");
        var pages = Pages(TimeProvider.System, new BudgetedStageReader("llm", ollama.Read, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90), ollama.ReadAsync));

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
