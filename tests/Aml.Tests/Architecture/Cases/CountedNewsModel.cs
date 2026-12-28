using System.Collections.Concurrent;
using Aml.Core.PublicTextReading.NewsModels.Asking;

namespace Aml.Tests.Architecture.Cases;

internal sealed class CountedNewsModel(Action? onTag = null, Exception? fail = null, ConcurrentQueue<string>? order = null) : INewsModel
{
    private int _active;
    public ConcurrentDictionary<string, int> Asked { get; } = new(StringComparer.Ordinal);
    public int Active => Volatile.Read(ref _active);
    public string Version => "test";

    public IReadOnlyList<TaggedSpan> Tag(string text)
    {
        Interlocked.Increment(ref _active);
        try
        {
            Asked.AddOrUpdate("T" + text, 1, (_, n) => n + 1);
            order?.Enqueue("tag");
            onTag?.Invoke();
            if (fail is not null) throw fail;
            var spans = new List<TaggedSpan>();
            for (var at = text.IndexOf("張文華", StringComparison.Ordinal); at >= 0; at = text.IndexOf("張文華", at + 3, StringComparison.Ordinal))
                spans.Add(new(at, 3, "PER-Suspect"));
            return spans;
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        Asked.AddOrUpdate("E" + string.Join('|', pairs), 1, (_, n) => n + 1);
        return [.. pairs.Select(_ => (IReadOnlyDictionary<string, float>)new Dictionary<string, float> { ["Indictment"] = 0.9f })];
    }
}
