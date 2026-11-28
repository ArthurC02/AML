using Aml.Core.Ports;

namespace Aml.Services;

/// <summary>
/// The stage readers of one pure reading (a Case's analysis, a received page's reading). A budgeted reader (the language
/// model) gets a fresh budget for that reading. One that reads asynchronously is asked before it, awaited with the caller's
/// token: a first pass of the same reading records the questions it asks that reader. They follow from the input alone
/// (StageVote asks every model for every item, whatever any answer), so the real pass asks the same ones in the same order
/// and is given the answers read here.
/// </summary>
internal static class StageReadAhead
{
    /// <param name="asksModels">False: the reading asks no model (no news), so nothing is read ahead and it runs once.</param>
    /// <param name="pass">Runs the pure reading once with the given readers (the recording pass).</param>
    public static async Task<List<IStageReader>> ReadersAsync(IReadOnlyList<IStageReader> stageModels, bool asksModels, Action<IReadOnlyList<IStageReader>> pass,
        TimeProvider clock, Func<IStageReader, IStageReader>? observeStageReader,
        Func<string, Func<Task<StageAnswer?>>, CancellationToken, Task<StageAnswer?>>? observeStageCall, CancellationToken ct)
    {
        var ahead = asksModels ? Ahead(stageModels) : [];
        var read = new Dictionary<IStageReader, IStageReader>();
        if (ahead.Count > 0)
        {
            var recorders = ahead.Select(b => new Recorder(b.Name)).ToList();
            pass(recorders);
            foreach (var (reader, recorder) in ahead.Zip(recorders))
                read[reader] = await reader.ReadAheadAsync(recorder.Questions, clock, observeStageCall, ct).ConfigureAwait(false);
        }
        return [.. stageModels.Select(r => read.TryGetValue(r, out var replay) ? replay
            : Observed(r is BudgetedStageReader b ? b.ForAnalysis(clock) : r, observeStageReader))];
    }

    /// <summary>The readers read ahead when the reading asks the models.</summary>
    public static List<BudgetedStageReader> Ahead(IReadOnlyList<IStageReader> stageModels) =>
        [.. stageModels.OfType<BudgetedStageReader>().Where(b => b.ReadsAsync)];

    private static IStageReader Observed(IStageReader reader, Func<IStageReader, IStageReader>? observe) => observe is null ? reader : observe(reader);

    // The first pass's reader: notes each question and gives no answer.
    private sealed class Recorder(string name) : IStageReader
    {
        public List<(string Text, IReadOnlyList<string> Names)> Questions { get; } = [];
        public string Name => name;
        public StageAnswer? Read(string text, IReadOnlyList<string> names)
        {
            Questions.Add((text, names));
            return null;
        }
    }
}
