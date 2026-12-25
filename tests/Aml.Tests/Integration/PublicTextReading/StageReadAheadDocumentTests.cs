using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.PublicTextReading;
using Aml.Services.PublicTextReading.Documents;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(BudgetedStageReader))]
public sealed class StageReadAheadDocumentTests : ServiceTestBase
{
    private const string Url = "https://news.example.test/a/9";
    private const string Text = "被告張文華（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。";

    private readonly DocumentStore _documents;

    public StageReadAheadDocumentTests() => _documents = new DocumentStore(_db);

    private LocalDocuments Documents(TimeProvider clock, INewsModel? newsModel,
        StageCallObserver? observeStageCall, params IStageReader[] stageReaders) =>
        new(_documents, (url, _) => Task.FromResult(new PageFetch(url.AbsoluteUri, "text/html", null, null, Text)), clock, newsModel, stageReaders,
            observeStageCall: observeStageCall);

    private static async Task<DocumentRecord> Fetch(LocalDocuments documents, bool lastAttempt, CancellationToken ct, string url = Url)
    {
        var queued = await documents.SubmittedDocumentAsync(url, transient: false, ct);
        await documents.FetchAsync(new PageJob(queued.DocumentId, url), (await documents.StoredAsync(queued.DocumentId, ct)).JobId!, lastAttempt, () => Task.CompletedTask, ct);
        return (await documents.GetAsync(queued.DocumentId, ct))!;
    }

    private sealed class Calls
    {
        public List<string> Sync { get; } = [];
        public List<string> Awaited { get; } = [];
    }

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
    public async Task A_document_read_ahead_stores_the_reading_and_makes_the_calls_of_the_model_read_inline(string step, string stage, string code)
    {
        var ct = TestContext.Current.CancellationToken;
        var (inlineCalls, aheadCalls) = (new Calls(), new Calls());

        var inline = await Fetch(Documents(new ManualTimeProvider(T0), null, null, new Classifier(), Llm(step, inlineCalls, ahead: false)), true, ct, Url + "0");
        var document = await Fetch(Documents(new ManualTimeProvider(T0), null, null, new Classifier(), Llm(step, aheadCalls, ahead: true)), true, ct);

        Assert.Equal(JsonSerializer.Serialize(inline.Persons, AmlJson.Options).Replace(inline.DocumentId.ToString(), document.DocumentId.ToString(), StringComparison.Ordinal),
            JsonSerializer.Serialize(document.Persons, AmlJson.Options));
        Assert.Equal((0, 1), (aheadCalls.Sync.Count, aheadCalls.Awaited.Count));
        Assert.Equal((1, 0), (inlineCalls.Sync.Count, inlineCalls.Awaited.Count));
        Assert.Equal(inlineCalls.Sync, aheadCalls.Awaited);
        Assert.Equal("60", aheadCalls.Awaited[0].Split(':')[^1]);
        var person = Assert.Single(document.Persons!);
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

        await Fetch(Documents(new ManualTimeProvider(T0), null, Observe, new Classifier(), Llm("C", calls, ahead: true)), true, ct);

        Assert.Equal(["llm"], observed);
        Assert.Equal((0, 1), (calls.Sync.Count, calls.Awaited.Count));
    }

    [Fact]
    public async Task The_news_models_run_once_for_both_passes()
    {
        var ct = TestContext.Current.CancellationToken;
        var model = new CountingModel();

        var document = await Fetch(Documents(new ManualTimeProvider(T0), model, null, new Classifier(), Llm("C", new Calls(), ahead: true)), true, ct);

        Assert.Equal(DocumentStatus.Read, document.Status);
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
