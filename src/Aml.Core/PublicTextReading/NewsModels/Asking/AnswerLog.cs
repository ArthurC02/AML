namespace Aml.Core.PublicTextReading.NewsModels.Asking;

/// <summary>An answer as the model gave it, in <see cref="EventLabels.All"/> order; <paramref name="First"/> when it came in the first asking that held pairs.</summary>
internal sealed record LoggedAnswer(string Mention, string Sentence, bool First, float[] Probabilities);

/// <summary>Records each event answer of one reading and passes everything through.</summary>
internal sealed class AnswerLog(INewsModel inner) : INewsModel
{
    private readonly List<LoggedAnswer> _answers = [];

    public IReadOnlyList<LoggedAnswer> Answers => _answers;

    public string Version => inner.Version;

    public Func<string, string, bool>? EventInputFits => inner.EventInputFits;

    public IEventEvidenceModels? EventEvidence => inner.EventEvidence;

    public IReadOnlyList<TaggedSpan> Tag(string text) => inner.Tag(text);

    // Answers not paired one to one with the questions are not paired by position, as the reading treats them.
    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        var answers = inner.Events(text, pairs);
        var first = _answers.Count == 0;
        if (answers.Count == pairs.Count)
            _answers.AddRange(pairs.Zip(answers, (q, a) => new LoggedAnswer(q.Mention, q.Sentence, first, [.. EventLabels.All.Select(l => a.GetValueOrDefault(l))])));
        return answers;
    }
}
