using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;

namespace Aml.Services.PublicTextReading.Stages;

internal sealed class NewsModelMemo(INewsModel inner, IEnumerable<EventScores> stored, CancellationToken stop) : INewsModel
{
    private readonly Dictionary<string, IReadOnlyList<TaggedSpan>> tags = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyDictionary<string, float>> events = stored.Where(scores => scores.Version == inner.Version)
        .SelectMany(scores => scores.Answers).DistinctBy(answer => answer.Key, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);

    public string Version => inner.Version;
    public IEventEvidenceModels? EventEvidence { get; } = inner.EventEvidence is { } evidence ? new Evidence(evidence, stop) : null;

    public IReadOnlyList<TaggedSpan> Tag(string text) => Kept(tags, text, () => inner.Tag(text), stop);

    public bool EventInputFits(string form, string sentence) => inner.EventInputFits(form, sentence);

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs) =>
        [.. pairs.Select(pair => Kept(events, EventScores.Key(pair.Mention, pair.Sentence), () => inner.Events([pair])[0], stop))];

    public EventScores Scores() => new(Version, events);

    private static T Kept<TKey, T>(Dictionary<TKey, T> kept, TKey key, Func<T> ask, CancellationToken stop) where TKey : notnull
    {
        stop.ThrowIfCancellationRequested();
        return kept.TryGetValue(key, out var answer) ? answer : kept[key] = ask();
    }

    private sealed class Evidence(IEventEvidenceModels inner, CancellationToken stop) : IEventEvidenceModels
    {
        private readonly Dictionary<string, TokenVectors> vectors = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Form, string Sentence, string Earlier), float[]?> contexts = [];

        public int Classification => inner.Classification;
        public int Separator => inner.Separator;
        public int Unknown => inner.Unknown;
        public float AdditionBar => inner.AdditionBar;
        public IReadOnlyList<TextToken> Tokens(string text) => Asked(() => inner.Tokens(text));
        public TokenVectors Vectors(string text) => Kept(vectors, text, () => inner.Vectors(text), stop);
        public float[]? InEarlierContext(string form, string sentence, string earlier) =>
            Kept(contexts, (form, sentence, earlier), () => inner.InEarlierContext(form, sentence, earlier), stop);
        public float[] SubjectReader(int[] ids, int segment) => Asked(() => inner.SubjectReader(ids, segment));
        public float[] CastReader(int[] ids, int segment) => Asked(() => inner.CastReader(ids, segment));
        public (float[] Person, float[] None) Participants(float[] rows, int occurrences, int people) => Asked(() => inner.Participants(rows, occurrences, people));
        public float[] EarlierParticipants(float[] rows, int occurrences, int people) => Asked(() => inner.EarlierParticipants(rows, occurrences, people));
        public float[] Owner(float[] rows, int count) => Asked(() => inner.Owner(rows, count));
        public float Addition(float[] features) => Asked(() => inner.Addition(features));

        private T Asked<T>(Func<T> ask)
        {
            stop.ThrowIfCancellationRequested();
            return ask();
        }
    }
}
