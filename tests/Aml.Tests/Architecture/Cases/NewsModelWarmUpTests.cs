using System.Collections.Concurrent;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Architecture.Cases;

/// <summary>
/// A Case's news models read the attached news while the language model's answers are awaited (CaseService,
/// watchlist-and-adverse-information.md#three-readers): each question is computed once, the stored analysis and explanation
/// are those of the same Case read without the wait, a failing model fails the Case as it would without it, and nothing of
/// the reading outlives the call.
/// </summary>
[Architecture(typeof(CaseService))]
public sealed class NewsModelWarmUpTests : ServiceTestBase
{
    // Only ends a hang: the order of events is set by the tests' gates. Long, as the warm-up is a task on the thread pool,
    // which a loaded machine can leave unstarted for seconds.
    private static readonly TimeSpan Bound = TimeSpan.FromMinutes(1);

    // GC-02 with one more sentence naming an invented defendant, whom the fake tagger tags as a suspect.
    private static CaseInput Input()
    {
        var files = GoldenCaseFiles.Read("GC-02");
        const string News = "新聞資訊_90000021.txt";
        files[News] += "\n被告張文華涉嫌詐欺，遭臺北地檢署提起公訴。";
        return TxtCaseReader.ReadFiles(files);
    }

    private sealed class Classifier : IStageReader
    {
        public string Name => "classifier";
        public StageAnswer? Read(string text, IReadOnlyList<string> names) => new(LegalStage.Indicted);
    }

    // The language model: answers CONVICTED synchronously (noting the call in order), and, with ahead, awaited.
    private static BudgetedStageReader Llm(ConcurrentQueue<string>? order = null, Func<CancellationToken, Task<StageAnswer?>>? ahead = null) =>
        new("llm", (_, _, _) =>
        {
            order?.Enqueue("llm");
            return new(LegalStage.Convicted);
        }, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90), ahead is null ? null : (_, _, _, ct) => ahead(ct));

    // Tags every 張文華 a suspect and gives each pair an indictment; counts each question, runs onTag inside Tag.
    private sealed class Model(Action? onTag = null, Exception? fail = null, ConcurrentQueue<string>? order = null) : INewsModel
    {
        private int _active;
        public ConcurrentDictionary<string, int> Asked { get; } = new(StringComparer.Ordinal);
        public int Active => Volatile.Read(ref _active);
        public string Version => "test";

        public IReadOnlyList<TaggedSpan> Tag(string text)
        {
            Interlocked.Increment(ref _active);
            try
            {
                Asked.AddOrUpdate("T" + text, 1, (_, n) => n + 1);
                order?.Enqueue("tag");
                onTag?.Invoke();
                if (fail is not null) throw fail;
                var spans = new List<TaggedSpan>();
                for (var at = text.IndexOf("張文華", StringComparison.Ordinal); at >= 0; at = text.IndexOf("張文華", at + 3, StringComparison.Ordinal))
                    spans.Add(new(at, 3, "PER-Suspect"));
                return spans;
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }

        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
        {
            Asked.AddOrUpdate("E" + string.Join('|', pairs), 1, (_, n) => n + 1);
            return [.. pairs.Select(_ => (IReadOnlyDictionary<string, float>)new Dictionary<string, float> { ["Indictment"] = 0.9f })];
        }
    }

    private CaseService Service(INewsModel model, BudgetedStageReader llm) =>
        new(_cases, new ManualTimeProvider(T0), TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs), newsModel: model, stageReaders: [new Classifier(), llm]);

    private async Task<(string Result, string Explanation, string? Version)> Stored(CaseService service, string key, CancellationToken ct)
    {
        await service.CreateAsync("s-" + key, new TriggerEventId("e-" + key), Input(), ct, caseId: new CaseId("c-" + key));
        var stored = (await _cases.GetAnalysisAsync(new CaseId("c-" + key), 1, ct))!;
        return (JsonSerializer.Serialize(stored.Result, AmlJson.Options), JsonSerializer.Serialize(stored.Explanation, AmlJson.Options), stored.Lineage!.NewsModelVersion);
    }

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
        var tagged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var taggedBeforeAnswer = false;
        var llm = Llm(ahead: async token =>
        {
            taggedBeforeAnswer = await Completes(tagged.Task, token);
            return new(LegalStage.Convicted);
        });

        await Service(new Model(onTag: () => tagged.TrySetResult()), llm).CreateAsync("s-overlap", new TriggerEventId("e-overlap"), Input(), ct, caseId: new CaseId("c-overlap"));

        Assert.True(taggedBeforeAnswer);
    }

    [Fact]
    public async Task Each_question_is_computed_once_and_the_Case_is_stored_as_without_the_wait()
    {
        var ct = TestContext.Current.CancellationToken;
        var (warm, inline) = (new Model(), new Model());

        var withWait = await Stored(Service(warm, Llm(ahead: _ => Task.FromResult<StageAnswer?>(new(LegalStage.Convicted)))), "warm", ct);
        var without = await Stored(Service(inline, Llm()), "inline", ct);

        Assert.Equal(without, withWait);
        Assert.Equal("test", withWait.Version);
        Assert.Equal(["E", "T"], warm.Asked.Keys.Select(k => k[..1]).Order(StringComparer.Ordinal));
        Assert.All(warm.Asked.Values, n => Assert.Equal(1, n));
        Assert.Equal(inline.Asked.OrderBy(a => a.Key, StringComparer.Ordinal), warm.Asked.OrderBy(a => a.Key, StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_failing_news_model_fails_the_Case_as_without_the_wait_and_leaves_no_unobserved_exception()
    {
        var ct = TestContext.Current.CancellationToken;
        const string Marker = "tagger failed (warm-up test)";
        var unobserved = new ConcurrentQueue<Exception>();
        void Note(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            if (e.Exception.Flatten().InnerExceptions.Any(x => x.Message == Marker)) unobserved.Enqueue(e.Exception);
        }
        TaskScheduler.UnobservedTaskException += Note;
        try
        {
            var warm = new Model(fail: new InvalidOperationException(Marker));
            var withWait = await Assert.ThrowsAnyAsync<Exception>(() => Service(warm, Llm(ahead: _ => Task.FromResult<StageAnswer?>(new(LegalStage.Convicted))))
                .CreateAsync("s-warm", new TriggerEventId("e-warm"), Input(), ct, caseId: new CaseId("c-warm")));
            var without = await Assert.ThrowsAnyAsync<Exception>(() => Service(new Model(fail: new InvalidOperationException(Marker)), Llm())
                .CreateAsync("s-inline", new TriggerEventId("e-inline"), Input(), ct, caseId: new CaseId("c-inline")));
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.Equal((typeof(InvalidOperationException), Marker), (without.GetType(), without.Message));
            Assert.Equal((without.GetType(), without.Message), (withWait.GetType(), withWait.Message));
            Assert.Equal(1, Assert.Single(warm.Asked).Value);
            Assert.Equal(0, (await _cases.GetAsync(new CaseId("c-warm"), ct))!.CurrentRevision);
            Assert.Empty(unobserved);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Note;
        }
    }

    [Fact]
    public async Task A_cancellation_while_the_language_model_is_awaited_ends_the_news_model_s_reading_first()
    {
        var ct = TestContext.Current.CancellationToken;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var (inTag, release) = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cts.Token.Register(() => cancelled.TrySetResult());
        var model = new Model(onTag: () =>
        {
            inTag.TrySetResult();
            release.Task.Wait(ct);
        });
        // The caller cancels once the news model is reading; the call then waits for the cancellation to reach it.
        var llm = Llm(ahead: async token =>
        {
            await inTag.Task.WaitAsync(Bound, ct);
            await cts.CancelAsync();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException("not reached");
        });

        var create = Service(model, llm).CreateAsync("s-cancel", new TriggerEventId("e-cancel"), Input(), cts.Token, caseId: new CaseId("c-cancel"));
        await cancelled.Task.WaitAsync(Bound, ct);
        var activeAtEnd = create.ContinueWith(_ => model.Active, ct, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        release.TrySetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => create);
        Assert.Equal(0, await activeAtEnd);
        // The tagging in progress ended; whether the events were still asked depends on when the stop reached the reading.
        Assert.Equal(1, Assert.Single(model.Asked, a => a.Key.StartsWith('T')).Value);
        Assert.Equal(0, (await _cases.GetAsync(new CaseId("c-cancel"), ct))!.CurrentRevision);
    }

    [Fact]
    public async Task Without_a_reader_read_ahead_the_news_model_reads_after_the_language_model()
    {
        var ct = TestContext.Current.CancellationToken;
        var order = new ConcurrentQueue<string>();

        await Service(new Model(order: order), Llm(order)).CreateAsync("s-sync", new TriggerEventId("e-sync"), Input(), ct, caseId: new CaseId("c-sync"));

        Assert.Equal(["llm", "tag"], order);
    }
}
