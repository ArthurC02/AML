using Aml.Core.Cases;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseService))]
public sealed class StageReadingsPortRetryTests : ServiceTestBase
{
    private static readonly TimeSpan Bound = TimeSpan.FromMinutes(1);

    private static CaseInput Input() => TxtCaseReader.ReadFiles(GoldenCaseFiles.Read("GC-02"));

    private sealed class Port(Func<IReadOnlyList<NewsStageRequest>, CancellationToken, IAsyncEnumerable<(string ReadingKey, NewsReading Reading)>> read) : INewsStageReadings
    {
        public int Calls { get; private set; }

        public IAsyncEnumerable<(string ReadingKey, NewsReading Reading)> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct)
        {
            Calls++;
            return read(requests, ct);
        }
    }

    private CaseRuns Service(INewsStageReadings port, INewsModel? newsModel = null) =>
        TestCases.Service(_cases, new ManualTimeProvider(T0), TestCases.Reading(port, newsModel));

    [Fact]
    public async Task A_reading_with_a_missing_model_answer_is_not_written_when_the_caller_retries()
    {
        var ct = TestContext.Current.CancellationToken;
        var port = new Port((requests, _) => requests.Each(r => new(NewsStageReading.Read(r.Texts, r.Names, [new FakeStageReader(StageReaderNames.LanguageModel, stage: null)]))));

        var attempt = new JobAttempt(new("j-1"), "", LastAttempt: false, T0, () => Task.CompletedTask, "test-worker");

        await Assert.ThrowsAsync<StageAnswerMissingException>(() =>
            Service(port).CreateAsync("s-missing", new TriggerEventId("e-missing"), Input(), ct, caseId: new CaseId("c-missing"), attempt: attempt));

        Assert.Equal(0, (await _cases.GetAsync(new CaseId("c-missing"), ct))!.CurrentRevision);
    }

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

        public bool EventInputFits(string form, string sentence) => true;

        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs) => [];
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
        var answer = new TaskCompletionSource<(string, NewsReading)>();
        var port = new Port((_, _) => new[] { answer.Task }.ToAsyncEnumerable().Select(async (Task<(string, NewsReading)> read, CancellationToken _) => await read));

        var create = Service(port, newsModel: model).CreateAsync("s-cancel", new TriggerEventId("e-cancel"), Input(), cts.Token, caseId: new CaseId("c-cancel"));
        await inTag.Task.WaitAsync(Bound, ct);
        await cts.CancelAsync();
        answer.TrySetCanceled(cts.Token);

        Assert.Equal((false, 1), (create.IsCompleted, model.Active));
        release.TrySetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => create);
        Assert.Equal((0, 1, 1), (model.Active, model.Tagged, port.Calls));
        Assert.Equal(0, (await _cases.GetAsync(new CaseId("c-cancel"), ct))!.CurrentRevision);
    }
}
