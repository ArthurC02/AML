using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;

namespace Aml.Services.PublicTextReading.Stages;

/// <summary>One time budget for all the language model's calls in one analysis or page reading
/// (watchlist-and-adverse-information.md#three-readers): a spent budget is a missing answer, so a slow model costs a Case
/// its answers, never its revision.</summary>
public sealed class BudgetedStageReader(string name, Func<string, IReadOnlyList<string>, TimeSpan, StageAnswer?> read, TimeSpan timeout, TimeSpan budget,
    Func<string, IReadOnlyList<string>, TimeSpan, CancellationToken, Task<StageAnswer?>>? readAsync = null, StageSecondLookModel? secondLook = null)
    : IStageReader
{
    public static readonly TimeSpan MinCall = TimeSpan.FromSeconds(2);

    public string Name => name;

    public bool ReadsAsync => readAsync is not null;

    internal bool Revisits => ReadsAsync && secondLook is not null;

    /// <summary>Outside an analysis: no budget.</summary>
    public StageAnswer? Read(string text, IReadOnlyList<string> names) => read(text, names, timeout);

    public IStageReader ForAnalysis(TimeProvider clock) => new Spending(name, read, timeout, budget, clock);

    /// <summary>The replayed answers give each question its answer once; a question not asked here is a missing answer, never a call.</summary>
    internal async Task<ReadAheadSession> ReadAheadSessionAsync(IReadOnlyList<(string Text, IReadOnlyList<string> Names)> questions, TimeProvider clock,
        StageCallObserver? observe, CancellationToken ct)
    {
        var spending = new Spending(name, read, timeout, budget, clock);
        var answers = new StageAnswers(name);
        foreach (var (text, names) in questions)
        {
            ct.ThrowIfCancellationRequested();
            answers.Add(text, names, await AnswerOrMissingAsync(spending, text, names, observe, ct).ConfigureAwait(false));
        }
        return new(answers, secondLook is null ? null : RevisitAsync);

        async Task<StageReaderResult> RevisitAsync(SecondLookRequest request, CancellationToken token)
        {
            var model = secondLook!;
            var started = clock.GetTimestamp();
            var result = await SecondLook.ReadAsync(request, new BudgetCheckedEmbedding(model.Embedding, spending.EnsureTime),
                (question, caller) => spending.CallAsync((limit, linked) => model.Read(question, limit, linked), caller), token,
                e => model.ObserveFailure?.Invoke(e, clock.GetElapsedTime(started))).ConfigureAwait(false);
            return result.Entry;
        }
    }

    private async Task<StageAnswer?> AnswerOrMissingAsync(Spending spending, string text, IReadOnlyList<string> names, StageCallObserver? observe,
        CancellationToken ct)
    {
        Task<StageAnswer?> Call() => spending.CallAsync((limit, token) => readAsync!(text, names, limit, token), ct);
        try
        {
            return await (observe is null ? Call() : observe(name, Call, ct)).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // as StageVote: a call that throws is a missing answer; only a cancellation by the caller stops the analysis
        catch (Exception e) when (e is not OutOfMemoryException && !ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    internal sealed record ReadAheadSession(StageAnswers Answers, Func<SecondLookRequest, CancellationToken, Task<StageReaderResult>>? Revisit);

    private sealed class Spending(string name, Func<string, IReadOnlyList<string>, TimeSpan, StageAnswer?> read, TimeSpan timeout, TimeSpan budget,
        TimeProvider clock) : IStageReader
    {
        private TimeSpan _spent;

        public string Name => name;

        public StageAnswer? Read(string text, IReadOnlyList<string> names)
        {
            var limit = Limit();
            var started = clock.GetTimestamp(); // monotonic: a system clock jump does not move the budget
            try
            {
                return read(text, names, limit);
            }
            finally
            {
                _spent += clock.GetElapsedTime(started);
            }
        }

        public async Task<T> CallAsync<T>(Func<TimeSpan, CancellationToken, Task<T>> call, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var limit = Limit();
            var started = clock.GetTimestamp();
            try
            {
                return await call(limit, ct).ConfigureAwait(false);
            }
            finally
            {
                _spent += clock.GetElapsedTime(started);
            }
        }

        private TimeSpan Limit()
        {
            var left = budget - _spent;
            return left < MinCall ? throw new StageBudgetSpentException() : left < timeout ? left : timeout;
        }

        public void EnsureTime() => _ = Limit();
    }

    private sealed class BudgetCheckedEmbedding(IStageEmbedding embedding, Action ensureTime) : IStageEmbedding
    {
        public IReadOnlyList<float[]> Embed(IReadOnlyList<string> inputs, CancellationToken ct)
        {
            ensureTime();
            return embedding.Embed(inputs, ct);
        }
    }
}

public sealed record StageSecondLookModel(IStageEmbedding Embedding, Func<SecondLookQuestion, TimeSpan, CancellationToken, Task<SecondLookReply?>> Read,
    Action<Exception, TimeSpan>? ObserveFailure = null);

internal sealed class StageAnswers(string name)
{
    private readonly Dictionary<Question, List<StageAnswer?>> _answers = [];

    public void Add(string text, IReadOnlyList<string> names, StageAnswer? answer)
    {
        var key = Question.Of(text, names);
        if (!_answers.TryGetValue(key, out var list)) _answers[key] = list = [];
        list.Add(answer);
    }

    public IStageReader Replay() => new ReplayReader(name, _answers.ToDictionary(kv => kv.Key, kv => new Queue<StageAnswer?>(kv.Value)));

    private sealed class ReplayReader(string name, Dictionary<Question, Queue<StageAnswer?>> answers) : IStageReader
    {
        public string Name => name;

        public StageAnswer? Read(string text, IReadOnlyList<string> names) =>
            answers.TryGetValue(Question.Of(text, names), out var queue) && queue.TryDequeue(out var answer) ? answer : null;
    }

    // Each name prefixed by its length, so no two lists of names make the same key.
    private readonly record struct Question(string Text, string Names)
    {
        public static Question Of(string text, IReadOnlyList<string> names) => new(text, string.Concat(names.Select(n => $"{n.Length}:{n}")));
    }
}

public sealed class StageBudgetSpentException() : Exception("The stage reader's budget for this analysis is spent");
