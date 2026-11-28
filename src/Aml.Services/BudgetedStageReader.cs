using Aml.Core.Ports;

namespace Aml.Services;

/// <summary>
/// A stage reader whose calls take a timeout (the language model), with one budget for all its calls in one analysis of a
/// Case or one reading of a received page (watchlist-and-adverse-information.md#three-readers, docs/decisions.md#sources-and-list-types). <see cref="StageReadAhead"/>
/// (for CaseService and PageService) takes <see cref="ForAnalysis"/> at the start of each analysis or page reading, or, with
/// <paramref name="readAsync"/>, <see cref="ReadAheadAsync"/> before it; there a call gets the
/// timeout or what is left of the budget, whichever is less, and with less than <see cref="MinCall"/> left the model is not
/// asked: it throws <see cref="StageBudgetSpentException"/>, which the vote takes as a missing answer (STAGE_READER_NO_ANSWER)
/// and the host logs by its type name. So a slow model costs a Case its answers, never its revision.
/// </summary>
/// <param name="read">One call of the model, cut off after the given time; throws when it cannot answer.</param>
/// <param name="readAsync">The same call awaited, with the caller's token; null: the model is only read synchronously.</param>
public sealed class BudgetedStageReader(string name, Func<string, IReadOnlyList<string>, TimeSpan, StageAnswer?> read, TimeSpan timeout, TimeSpan budget,
    Func<string, IReadOnlyList<string>, TimeSpan, CancellationToken, Task<StageAnswer?>>? readAsync = null)
    : IStageReader
{
    /// <summary>Less than this left of the budget is not worth a call.</summary>
    public static readonly TimeSpan MinCall = TimeSpan.FromSeconds(2);

    public string Name => name;

    /// <summary>Whether <see cref="ReadAheadAsync"/> can await the model's calls.</summary>
    public bool ReadsAsync => readAsync is not null;

    /// <summary>Outside an analysis: one call with its own timeout, no budget.</summary>
    public StageAnswer? Read(string text, IReadOnlyList<string> names) => read(text, names, timeout);

    /// <summary>The reader for one analysis, spending one budget on the time its calls take by <paramref name="clock"/>.</summary>
    public IStageReader ForAnalysis(TimeProvider clock) => new Spending(name, read, timeout, budget, clock);

    /// <summary>
    /// Asks the model each of one analysis's <paramref name="questions"/>, in order and awaited, under the budget and limits
    /// of <see cref="ForAnalysis"/>, and returns the reader that analysis reads: it gives each question the answer read here,
    /// once; a failure, or a question not asked here, is a missing answer (null), never a call. A cancelled
    /// <paramref name="ct"/> throws and no further call starts.
    /// </summary>
    /// <param name="observe">Wraps each call, given the reader's name and <paramref name="ct"/> (the host logs a missing
    /// answer); it must return what the call returns or rethrow.</param>
    public async Task<IStageReader> ReadAheadAsync(IReadOnlyList<(string Text, IReadOnlyList<string> Names)> questions, TimeProvider clock,
        Func<string, Func<Task<StageAnswer?>>, CancellationToken, Task<StageAnswer?>>? observe, CancellationToken ct)
    {
        var spending = new Spending(name, read, timeout, budget, clock);
        var answers = new Dictionary<Question, Queue<StageAnswer?>>();
        foreach (var (text, names) in questions)
        {
            ct.ThrowIfCancellationRequested();
            Task<StageAnswer?> Call() => spending.ReadAsync(text, names, readAsync!, ct);
            StageAnswer? answer;
            try
            {
                answer = await (observe is null ? Call() : observe(name, Call, ct)).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // as StageVote: a call that throws is a missing answer; only a cancellation by the caller stops the analysis
            catch (Exception e) when (e is not OutOfMemoryException && !ct.IsCancellationRequested)
#pragma warning restore CA1031
            {
                answer = null;
            }
            var key = Question.Of(text, names);
            if (!answers.TryGetValue(key, out var queue)) answers[key] = queue = new();
            queue.Enqueue(answer);
        }
        return new Replay(name, answers);
    }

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

        public async Task<StageAnswer?> ReadAsync(string text, IReadOnlyList<string> names,
            Func<string, IReadOnlyList<string>, TimeSpan, CancellationToken, Task<StageAnswer?>> readAsync, CancellationToken ct)
        {
            var limit = Limit();
            var started = clock.GetTimestamp();
            try
            {
                return await readAsync(text, names, limit, ct).ConfigureAwait(false);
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
    }

    // The answers read ahead, each given once to the question it was read for.
    private sealed class Replay(string name, Dictionary<Question, Queue<StageAnswer?>> answers) : IStageReader
    {
        public string Name => name;

        public StageAnswer? Read(string text, IReadOnlyList<string> names) =>
            answers.TryGetValue(Question.Of(text, names), out var queue) && queue.TryDequeue(out var answer) ? answer : null;
    }

    // One question: the text, and each name prefixed by its length, so no two lists of names make the same key.
    private readonly record struct Question(string Text, string Names)
    {
        public static Question Of(string text, IReadOnlyList<string> names) => new(text, string.Concat(names.Select(n => $"{n.Length}:{n}")));
    }
}

/// <summary>The language model was not asked: less than <see cref="BudgetedStageReader.MinCall"/> was left of this analysis's budget.</summary>
public sealed class StageBudgetSpentException() : Exception("The stage reader's budget for this analysis is spent");
