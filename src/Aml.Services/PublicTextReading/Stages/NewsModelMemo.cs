using System.Collections.Concurrent;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading.Stages;

/// <summary>Tags, events, evidence vectors and earlier-context readings computed once per input for one analysis, page reading or readText
/// request, the other evidence models asked each time; an answer that throws throws the same exception to every caller.</summary>
public sealed class NewsModelMemo(INewsModel inner) : INewsModel
{
    private readonly ConcurrentDictionary<string, Lazy<IReadOnlyList<TaggedSpan>>> _tags = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<IReadOnlyList<IReadOnlyDictionary<string, float>>>> _events = new(StringComparer.Ordinal);

    private readonly Evidence? _evidence = inner.EventEvidence is { } evidence ? new Evidence(evidence) : null;

    public string Version => inner.Version;
    public Func<string, string, bool>? EventInputFits => inner.EventInputFits;
    public IEventEvidenceModels? EventEvidence => _evidence;

    public static INewsModel? ForReading(INewsModel? model, IReadOnlyList<IStageReader> stageModels, bool asksModels) =>
        model is not null && asksModels && StageReadAhead.Ahead(stageModels).Count > 0 ? new NewsModelMemo(model) : model;

    public IReadOnlyList<TaggedSpan> Tag(string text) =>
        _tags.GetOrAdd(text, t => new(() => inner.Tag(t), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) =>
        Cached($"{text.Length}:{text}", pairs, () => inner.Events(text, pairs));

    /// <summary>Checked before the memo is asked, so a cancellation is never kept as an answer.</summary>
    public INewsModel Until(CancellationToken stop) => new Stoppable(this, stop);

    private sealed class Stoppable(NewsModelMemo memo, CancellationToken stop) : INewsModel
    {
        private readonly Evidence? _evidence = memo._evidence?.Until(stop);

        public string Version => memo.Version;
        public Func<string, string, bool>? EventInputFits => memo.EventInputFits;
        public IEventEvidenceModels? EventEvidence => _evidence;
        public IReadOnlyList<TaggedSpan> Tag(string text) { stop.ThrowIfCancellationRequested(); return memo.Tag(text); }
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) { stop.ThrowIfCancellationRequested(); return memo.Events(text, pairs); }
    }

    private IReadOnlyList<IReadOnlyDictionary<string, float>> Cached(string prefix, IReadOnlyList<(string Mention, string Sentence)> pairs,
        Func<IReadOnlyList<IReadOnlyDictionary<string, float>>> events)
    {
        // Each part prefixed by its length, so no two lists of pairs make the same key.
        var key = prefix + string.Concat(pairs.Select(p => $"{p.Mention.Length}:{p.Mention}{p.Sentence.Length}:{p.Sentence}"));
        return _events.GetOrAdd(key, _ => new(events, LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    // The memo's evidence and each stoppable reader's share one cache; every call is a point where a stop is taken, before the cache is asked.
    private sealed class Evidence(IEventEvidenceModels inner,
        ConcurrentDictionary<string, Lazy<TokenVectors>> vectors, ConcurrentDictionary<string, Lazy<float[]?>> contexts, CancellationToken stop) : IEventEvidenceModels
    {
        public Evidence(IEventEvidenceModels inner) : this(inner, new(StringComparer.Ordinal), new(StringComparer.Ordinal), CancellationToken.None) { }

        public Evidence Until(CancellationToken stop) => new(inner, vectors, contexts, stop);

        public string Version => inner.Version;
        public int Classification => inner.Classification;
        public int Separator => inner.Separator;
        public int Unknown => inner.Unknown;
        public float AdditionBar => inner.AdditionBar;
        public IReadOnlyList<TextToken> Tokens(string text) => Checked(() => inner.Tokens(text));

        public TokenVectors Vectors(string text) =>
            Checked(() => vectors.GetOrAdd(text, t => new(() => inner.Vectors(t), LazyThreadSafetyMode.ExecutionAndPublication)).Value);

        public float[]? InEarlierContext(string form, string sentence, string earlier) =>
            Checked(() => contexts.GetOrAdd($"{form.Length}:{form}{sentence.Length}:{sentence}{earlier.Length}:{earlier}",
                _ => new(() => inner.InEarlierContext(form, sentence, earlier), LazyThreadSafetyMode.ExecutionAndPublication)).Value);

        public float[] SubjectReader(int[] ids, int segment) => Checked(() => inner.SubjectReader(ids, segment));
        public float[] CastReader(int[] ids, int segment) => Checked(() => inner.CastReader(ids, segment));
        public (float[] Person, float[] None) Participants(float[] rows, int occurrences, int people) => Checked(() => inner.Participants(rows, occurrences, people));
        public float[] EarlierParticipants(float[] rows, int occurrences, int people) => Checked(() => inner.EarlierParticipants(rows, occurrences, people));
        public float[] Owner(float[] rows, int count) => Checked(() => inner.Owner(rows, count));
        public float Addition(float[] features) => Checked(() => inner.Addition(features));

        private T Checked<T>(Func<T> call)
        {
            stop.ThrowIfCancellationRequested();
            return call();
        }
    }
}
