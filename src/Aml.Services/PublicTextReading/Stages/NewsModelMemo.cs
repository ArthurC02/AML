using Aml.Core.PublicTextReading.NewsModels.Asking;

namespace Aml.Services.PublicTextReading.Stages;

internal sealed class NewsModelMemo(INewsModel inner, IEnumerable<EventScores> stored, CancellationToken stop) : INewsModel
{
    private readonly Dictionary<string, IReadOnlyList<TaggedSpan>> tags = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyDictionary<string, float>> events = stored.Where(scores => scores.Version == inner.Version)
        .SelectMany(scores => scores.Answers).DistinctBy(answer => answer.Key, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);

    public string Version => inner.Version;

    public IReadOnlyList<TaggedSpan> Tag(string text) => Kept(tags, text, () => inner.Tag(text));

    public bool EventInputFits(string form, string sentence) => inner.EventInputFits(form, sentence);

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs) =>
        [.. pairs.Select(pair => Kept(events, EventScores.Key(pair.Mention, pair.Sentence), () => inner.Events([pair])[0]))];

    public EventScores Scores() => new(Version, events);

    private T Kept<T>(Dictionary<string, T> kept, string key, Func<T> ask)
    {
        stop.ThrowIfCancellationRequested();
        return kept.TryGetValue(key, out var answer) ? answer : kept[key] = ask();
    }
}
