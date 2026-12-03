using System.Collections.Concurrent;
using Aml.Core.Ports;

namespace Aml.Services;

/// <summary>
/// The news models for one analysis of a Case, asked from two threads (the warm-up while the language model is awaited, then
/// the real explanation), or for the two passes of one received page's reading: each answer is computed once, by text (and
/// pairs), ordinal. An answer that throws throws the same exception
/// to every caller, as the model would at that call.
/// </summary>
internal sealed class NewsModelMemo(INewsModel inner) : INewsModel
{
    private readonly ConcurrentDictionary<string, Lazy<IReadOnlyList<TaggedSpan>>> _tags = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<IReadOnlyList<IReadOnlyDictionary<string, float>>>> _events = new(StringComparer.Ordinal);

    public string Version => inner.Version;

    /// <summary>A memo of <paramref name="model"/> when the reading runs twice (it asks the models and a reader is read
    /// ahead, <see cref="StageReadAhead"/>); otherwise the model itself.</summary>
    public static INewsModel? ForReading(INewsModel? model, IReadOnlyList<IStageReader> stageModels, bool asksModels) =>
        model is not null && asksModels && StageReadAhead.Ahead(stageModels).Count > 0 ? new NewsModelMemo(model) : model;

    public IReadOnlyList<TaggedSpan> Tag(string text) =>
        _tags.GetOrAdd(text, t => new(() => inner.Tag(t), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs) =>
        Cached("1", pairs, () => inner.Events(pairs));

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) =>
        Cached($"2{text.Length}:{text}", pairs, () => inner.Events(text, pairs));

    /// <summary>This memo for a reader that stops asking once the token is cancelled. The check is made before the memo is
    /// asked, so a cancellation is never kept as an answer.</summary>
    public INewsModel Until(CancellationToken stop) => new Stoppable(this, stop);

    private sealed class Stoppable(NewsModelMemo memo, CancellationToken stop) : INewsModel
    {
        public string Version => memo.Version;
        public IReadOnlyList<TaggedSpan> Tag(string text) { stop.ThrowIfCancellationRequested(); return memo.Tag(text); }
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs) { stop.ThrowIfCancellationRequested(); return memo.Events(pairs); }
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) { stop.ThrowIfCancellationRequested(); return memo.Events(text, pairs); }
    }

    private IReadOnlyList<IReadOnlyDictionary<string, float>> Cached(string prefix, IReadOnlyList<(string Mention, string Sentence)> pairs,
        Func<IReadOnlyList<IReadOnlyDictionary<string, float>>> events)
    {
        // Each part prefixed by its length, so no two lists of pairs make the same key.
        var key = prefix + string.Concat(pairs.Select(p => $"{p.Mention.Length}:{p.Mention}{p.Sentence.Length}:{p.Sentence}"));
        return _events.GetOrAdd(key, _ => new(events, LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }
}
