using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Core.PublicTextReading.NewsModels.Asking;

internal sealed class AnswerLog(INewsModel inner) : INewsModel
{
    private readonly List<LoggedAnswer> _answers = [];

    public IReadOnlyList<LoggedAnswer> Answers => _answers;

    public string Version => inner.Version;

    public bool EventInputFits(string form, string sentence) => inner.EventInputFits(form, sentence);

    public IReadOnlyList<TaggedSpan> Tag(string text) => inner.Tag(text);

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        var answers = inner.Events(pairs);
        var first = _answers.Count == 0;
        _answers.AddRange(pairs.Zip(answers, (q, a) => new LoggedAnswer(q.Mention, q.Sentence, first, [.. EventLabels.All.Select(l => a.GetValueOrDefault(l))])));
        return answers;
    }
}
