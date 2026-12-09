using Aml.Core.Screening.Stage;

namespace Aml.Services;

/// <summary>
/// The stage readers of one pure reading (a Case's analysis, a received page's reading). A budgeted reader (the language
/// model) gets a fresh budget for that reading. One that reads asynchronously is asked before it, awaited with the caller's
/// token: a first pass of the same reading records the questions it asks that reader. They follow from the input alone
/// (StageVote asks every model for every item, whatever any answer), so the real pass asks the same ones in the same order
/// and is given the answers read here. With the second look configured, the same pass records the groups of votes; once
/// their first answers are in, it plans and awaits the follow-up using that reader's remaining budget.
/// </summary>
internal static class StageReadAhead
{
    /// <param name="asksModels">False: the reading asks no model (no news), so nothing is read ahead and it runs once.</param>
    /// <param name="pass">Runs the pure reading once with the given readers (the recording pass).</param>
    public static async Task<List<IStageReader>> ReadersAsync(IReadOnlyList<IStageReader> stageModels, bool asksModels, Action<IReadOnlyList<IStageReader>> pass,
        TimeProvider clock, StageReaderObserver? observeStageReader,
        StageCallObserver? observeStageCall, CancellationToken ct)
    {
        var ahead = asksModels ? Ahead(stageModels) : [];
        if (ahead.Count == 0) return [.. stageModels.Select(ForReading)];

        var llm = SecondLook.Applies(stageModels)
            ? ahead.Find(r => r.Name == StageReaderNames.LanguageModel && r.Revisits) : null;
        var grouped = llm is null ? null : new GroupRecorder(llm.Name);
        var captured = llm is null ? ahead.Cast<IStageReader>() : stageModels;
        var recorders = captured.Select(reader => (Reader: reader, Recorder: reader == llm ? grouped! : new Recorder(reader.Name))).ToArray();
        pass([.. recorders.Select(r => r.Recorder)]);

        var read = new Dictionary<IStageReader, BudgetedStageReader.ReadAheadSession>();
        foreach (var (reader, recorder) in recorders)
        {
            ct.ThrowIfCancellationRequested();
            read[reader] = reader is BudgetedStageReader { ReadsAsync: true } asyncReader
                ? await asyncReader.ReadAheadSessionAsync(recorder.Questions, clock, observeStageCall, ct).ConfigureAwait(false)
                : new(ReadSynchronous(ForReading(reader), recorder.Questions, ct), null);
        }

        var replay = stageModels.Select(r => read.TryGetValue(r, out var session) ? session.Answers.Replay() : ForReading(r)).ToList();
        if (llm is not null && grouped is not null)
        {
            var index = replay.FindIndex(r => r.Name == llm.Name);
            var classifier = read.Single(kv => kv.Key.Name == StageReaderNames.Classifier).Value.Answers.Replay();
            var completed = await RevisitAsync(grouped.Groups, classifier, read[llm], ct).ConfigureAwait(false);
            replay[index] = new ReplayedSecondLook(replay[index], completed);
        }
        return replay;

        IStageReader ForReading(IStageReader reader) =>
            Observed(reader is BudgetedStageReader b ? b.ForAnalysis(clock) : reader, observeStageReader);
    }

    /// <summary>The readers read ahead when the reading asks the models.</summary>
    public static List<BudgetedStageReader> Ahead(IReadOnlyList<IStageReader> stageModels) =>
        [.. stageModels.OfType<BudgetedStageReader>().Where(b => b.ReadsAsync)];

    private static IStageReader Observed(IStageReader reader, StageReaderObserver? observe) => observe is null ? reader : observe(reader);

    private static StageAnswers ReadSynchronous(IStageReader reader, IReadOnlyList<(string Text, IReadOnlyList<string> Names)> questions, CancellationToken ct)
    {
        var answers = new StageAnswers(reader.Name);
        foreach (var (text, names) in questions)
        {
            ct.ThrowIfCancellationRequested();
            StageAnswer? answer;
            try
            {
                answer = reader.Read(text, names);
            }
#pragma warning disable CA1031 // As the vote: a model failure is a missing answer, not an analysis failure.
            catch (Exception e) when (e is not OutOfMemoryException && !ct.IsCancellationRequested)
#pragma warning restore CA1031
            {
                answer = null;
            }
            answers.Add(text, names, answer);
        }
        return answers;
    }

    private static async Task<Queue<CompletedGroup>> RevisitAsync(IReadOnlyList<Group> groups, IStageReader classifier,
        BudgetedStageReader.ReadAheadSession llm, CancellationToken ct)
    {
        var languageModel = llm.Answers.Replay();
        var revisit = llm.Revisit ?? throw new InvalidOperationException("The budgeted reader cannot answer a second look.");
        var completed = new Queue<CompletedGroup>();
        foreach (var group in groups)
        {
            ct.ThrowIfCancellationRequested();
            var voted = group.Items.Select(item => item with
            {
                Classifier = classifier.Read(item.Text, group.Names)?.Stage,
                LanguageModel = languageModel.Read(item.Text, group.Names)?.Stage,
            }).ToArray();
            var answers = await AnswersAsync(SecondLook.Plan(voted, group.Names), revisit, ct).ConfigureAwait(false);
            completed.Enqueue(new(voted, group.Names, answers));
        }
        ct.ThrowIfCancellationRequested();
        return completed;
    }

    // The second look's answer for each item its plan asks about, in order; none for the others.
    private static async Task<StageReaderResult?[]> AnswersAsync(IReadOnlyList<SecondLookRequest?> plan,
        Func<SecondLookRequest, CancellationToken, Task<StageReaderResult>> revisit, CancellationToken ct)
    {
        var answers = new StageReaderResult?[plan.Count];
        for (var i = 0; i < plan.Count; i++)
            if (plan[i] is { } request)
                answers[i] = await revisit(request, ct).ConfigureAwait(false);
        return answers;
    }

    // The first pass's reader: notes each question and gives no answer.
    private class Recorder(string name) : IStageReader
    {
        public List<(string Text, IReadOnlyList<string> Names)> Questions { get; } = [];
        public string Name => name;
        public StageAnswer? Read(string text, IReadOnlyList<string> names)
        {
            Questions.Add((text, names));
            return null;
        }
    }

    private sealed record Group(IReadOnlyList<SecondLookItem> Items, IReadOnlyList<string> Names);

    private sealed record CompletedGroup(IReadOnlyList<SecondLookItem> Items, IReadOnlyList<string> Names, IReadOnlyList<StageReaderResult?> Answers);

    private sealed class GroupRecorder(string name) : Recorder(name), IStageSecondLook
    {
        public List<Group> Groups { get; } = [];

        public IReadOnlyList<StageReaderResult?> Revisit(IReadOnlyList<SecondLookItem> items, IReadOnlyList<string> names)
        {
            Groups.Add(new(items, names));
            return new StageReaderResult?[items.Count];
        }
    }

    private sealed class ReplayedSecondLook(IStageReader reader, Queue<CompletedGroup> groups) : IStageSecondLook
    {
        public string Name => reader.Name;

        public StageAnswer? Read(string text, IReadOnlyList<string> names) => reader.Read(text, names);

        public IReadOnlyList<StageReaderResult?> Revisit(IReadOnlyList<SecondLookItem> items, IReadOnlyList<string> names) =>
            groups.TryDequeue(out var group) && items.SequenceEqual(group.Items) && names.SequenceEqual(group.Names, StringComparer.Ordinal)
                ? group.Answers : throw new InvalidOperationException("The analysis did not replay the same group of stage votes.");
    }
}
