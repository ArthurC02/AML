using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;

namespace Aml.Services.PublicTextReading.Stages;

internal sealed class StageReadAhead(IReadOnlyList<IStageReader> models, TimeProvider clock, StageObservers observers)
{
    public IReadOnlyList<IStageReader> Models => models;

    public async Task<List<IStageReader>> ReadersAsync(bool asksModels, Action<IReadOnlyList<IStageReader>> pass, CancellationToken ct)
    {
        var ahead = asksModels ? Ahead(models) : [];
        if (ahead.Count == 0) return [.. models.Select(ForReading)];

        var llm = SecondLook.Applies(models)
            ? ahead.Find(r => r.Name == StageReaderNames.LanguageModel && r.Revisits) : null;
        var grouped = llm is null ? null : new GroupRecorder(llm.Name);
        var captured = llm is null ? ahead.Cast<IStageReader>() : models;
        var recorders = captured.Select(reader => (Reader: reader, Recorder: reader == llm ? grouped! : new Recorder(reader.Name))).ToArray();
        pass([.. recorders.Select(r => r.Recorder)]);

        var read = new Dictionary<IStageReader, BudgetedStageReader.ReadAheadSession>();
        foreach (var (reader, recorder) in recorders) read[reader] = await SessionAsync(reader, recorder.Questions, ct).ConfigureAwait(false);

        var replay = models.Select(r => read.TryGetValue(r, out var session) ? session.Answers.Replay() : ForReading(r)).ToList();
        if (llm is null || grouped is null) return replay;
        var index = replay.FindIndex(r => r.Name == llm.Name);
        var classifier = read.Single(kv => kv.Key.Name == StageReaderNames.Classifier).Value.Answers.Replay();
        var completed = await RevisitAsync(grouped.Groups, classifier, read[llm], ct).ConfigureAwait(false);
        replay[index] = new ReplayedSecondLook(replay[index], completed);
        return replay;
    }

    public static List<BudgetedStageReader> Ahead(IReadOnlyList<IStageReader> stageModels) =>
        [.. stageModels.OfType<BudgetedStageReader>().Where(b => b.ReadsAsync)];

    private IStageReader ForReading(IStageReader reader)
    {
        var budgeted = reader is BudgetedStageReader b ? b.ForAnalysis(clock) : reader;
        return observers.Reader is { } observe ? observe(budgeted) : budgeted;
    }

    private async Task<BudgetedStageReader.ReadAheadSession> SessionAsync(IStageReader reader, IReadOnlyList<(string Text, IReadOnlyList<string> Names)> questions, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return reader is BudgetedStageReader { ReadsAsync: true } asyncReader
            ? await asyncReader.ReadAheadSessionAsync(questions, clock, observers.Call, ct).ConfigureAwait(false)
            : new(ReadSynchronous(ForReading(reader), questions, ct), null);
    }

    private static StageAnswers ReadSynchronous(IStageReader reader, IReadOnlyList<(string Text, IReadOnlyList<string> Names)> questions, CancellationToken ct)
    {
        var answers = new StageAnswers(reader.Name);
        foreach (var (text, names) in questions)
        {
            ct.ThrowIfCancellationRequested();
            answers.Add(text, names, AnswerOrMissing(reader, text, names, ct));
        }
        return answers;
    }

    private static StageAnswer? AnswerOrMissing(IStageReader reader, string text, IReadOnlyList<string> names, CancellationToken ct)
    {
        try
        {
            return reader.Read(text, names);
        }
#pragma warning disable CA1031
        catch (Exception e) when (e is not OutOfMemoryException && !ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            return null;
        }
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

    private static async Task<StageReaderResult?[]> AnswersAsync(IReadOnlyList<SecondLookRequest?> plan,
        Func<SecondLookRequest, CancellationToken, Task<StageReaderResult>> revisit, CancellationToken ct)
    {
        var answers = new StageReaderResult?[plan.Count];
        for (var i = 0; i < plan.Count; i++)
            answers[i] = plan[i] is { } request ? await revisit(request, ct).ConfigureAwait(false) : null;
        return answers;
    }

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
