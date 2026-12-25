using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Core.PublicTextReading.NewsModels.Asking;

internal sealed class AnswerLog(INewsModel inner) : INewsModel
{
    private readonly List<LoggedAnswer> _answers = [];

    public IReadOnlyList<LoggedAnswer> Answers => _answers;

    public string Version => inner.Version;

    public Func<string, string, bool>? EventInputFits => inner.EventInputFits;

    public IEventEvidenceModels? EventEvidence => inner.EventEvidence;

    public IReadOnlyList<TaggedSpan> Tag(string text) => inner.Tag(text);

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        var answers = inner.Events(text, pairs);
        var first = _answers.Count == 0;
        if (answers.Count == pairs.Count)
            _answers.AddRange(pairs.Zip(answers, (q, a) => new LoggedAnswer(q.Mention, q.Sentence, first, [.. EventLabels.All.Select(l => a.GetValueOrDefault(l))])));
        return answers;
    }
}
