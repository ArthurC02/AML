using System.Collections.Concurrent;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseService))]
public sealed class NewsModelWarmUpTests : ServiceTestBase
{
    private static readonly TimeSpan Bound = TimeSpan.FromMinutes(1);

    private static CaseInput Input()
    {
        var files = GoldenCaseFiles.Read("GC-02");
        const string News = "新聞資訊_90000021.txt";
        files[News] += "\n被告張文華涉嫌詐欺，遭臺北地檢署提起公訴。";
        return TxtCaseReader.ReadFiles(files);
    }

    private static FakeStageReader Llm() => new("llm", LegalStage.Convicted);

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private CaseService Service(INewsModel model, FakeStageReader llm) =>
        TestCases.Service(_cases, new ManualTimeProvider(T0), TestCases.Reading(new ManualTimeProvider(T0), model, new FakeStageReader("classifier", LegalStage.Indicted), llm));

    private static async Task<bool> Completes(Task task, CancellationToken ct)
    {
        try
        {
            await task.WaitAsync(Bound, ct);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    [Fact]
    public async Task The_news_model_reads_while_the_language_model_is_awaited()
    {
        var ct = TestContext.Current.CancellationToken;
        var tagged = Signal();
        var taggedBeforeAnswer = false;
        var llm = FakeStageReader.Llm(async call =>
        {
            taggedBeforeAnswer = await Completes(tagged.Task, call.Token);
            return new(LegalStage.Convicted);
        });

        await Service(new CountedNewsModel(onTag: () => tagged.TrySetResult()), llm).CreateAsync("s-overlap", new TriggerEventId("e-overlap"), Input(), ct, caseId: new CaseId("c-overlap"));

        Assert.True(taggedBeforeAnswer);
    }

    [Fact]
    public async Task Each_question_is_computed_once()
    {
        var ct = TestContext.Current.CancellationToken;
        var warm = new CountedNewsModel();

        await Service(warm, Llm()).CreateAsync("s-warm", new TriggerEventId("e-warm"), Input(), ct, caseId: new CaseId("c-warm"));

        Assert.Equal("test", (await _cases.GetAnalysisAsync(new CaseId("c-warm"), 1, ct))!.Lineage!.NewsModelVersion);
        Assert.Equal(["E", "T"], warm.Asked.Keys.Select(k => k[..1]).Distinct().Order(StringComparer.Ordinal));
        Assert.All(warm.Asked.Values, n => Assert.Equal(1, n));
    }

    private sealed class UnobservedFailures : IDisposable
    {
        private readonly string _message;

        public UnobservedFailures(string message)
        {
            _message = message;
            TaskScheduler.UnobservedTaskException += Note;
        }

        public ConcurrentQueue<Exception> Seen { get; } = new();

        public void Dispose() => TaskScheduler.UnobservedTaskException -= Note;

        private void Note(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            if (e.Exception.Flatten().InnerExceptions.Any(x => x.Message == _message)) Seen.Enqueue(e.Exception);
        }
    }

    [Fact]
    public async Task A_failing_news_model_fails_the_Case_with_its_own_exception_and_leaves_none_unobserved()
    {
        var ct = TestContext.Current.CancellationToken;
        const string Marker = "tagger failed (warm-up test)";
        using var watch = new UnobservedFailures(Marker);
        var unobserved = watch.Seen;
        var warm = new CountedNewsModel(fail: new InvalidOperationException(Marker));
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => Service(warm, Llm())
            .CreateAsync("s-warm", new TriggerEventId("e-warm"), Input(), ct, caseId: new CaseId("c-warm")));
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.Equal(Marker, failure.Message);
        Assert.Equal(1, Assert.Single(warm.Asked).Value);
        Assert.Equal(0, (await _cases.GetAsync(new CaseId("c-warm"), ct))!.CurrentRevision);
        Assert.Empty(unobserved);
    }

    private static FakeStageReader CancellingOnceTagging(Task inTag, CancellationTokenSource cts, CancellationToken ct) => FakeStageReader.Llm(async call =>
    {
        await inTag.WaitAsync(Bound, ct);
        await cts.CancelAsync();
        await Task.Delay(Timeout.Infinite, call.Token);
        throw new InvalidOperationException("not reached");
    });

    [Fact]
    public async Task A_cancellation_while_the_language_model_is_awaited_ends_the_news_model_s_reading_first()
    {
        var ct = TestContext.Current.CancellationToken;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var (inTag, release, cancelled) = (Signal(), Signal(), Signal());
        using var registration = cts.Token.Register(() => cancelled.TrySetResult());
        var model = new CountedNewsModel(onTag: () =>
        {
            inTag.TrySetResult();
            release.Task.Wait(ct);
        });
        var llm = CancellingOnceTagging(inTag.Task, cts, ct);

        var create = Service(model, llm).CreateAsync("s-cancel", new TriggerEventId("e-cancel"), Input(), cts.Token, caseId: new CaseId("c-cancel"));
        await cancelled.Task.WaitAsync(Bound, ct);
        var activeAtEnd = create.ContinueWith(_ => model.Active, ct, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        release.TrySetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => create);
        Assert.Equal(0, await activeAtEnd);
        Assert.Equal(1, Assert.Single(model.Asked, a => a.Key.StartsWith('T')).Value);
        Assert.Equal(0, (await _cases.GetAsync(new CaseId("c-cancel"), ct))!.CurrentRevision);
    }
}
