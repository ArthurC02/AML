using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;

namespace Aml.Tests;

internal sealed class FakeNewsModel(IReadOnlyDictionary<string, string> roles, params (string Mention, string Word, string Label, float P)[] events) : INewsModel
{
    public string Version { get; init; } = "ner:test ev:test";

    public int Classifications { get; private set; }

    public List<(string Mention, string Sentence)> Asked { get; } = [];

    public IEventEvidenceModels? EventEvidence { get; init; }

    public IReadOnlyList<TaggedSpan> Tag(string text)
    {
        var kept = new List<TaggedSpan>();
        foreach (var s in roles.SelectMany(r => Occurrences(text, r.Key).Select(at => new TaggedSpan(at, r.Key.Length, r.Value)))
                     .OrderBy(s => s.Start).ThenByDescending(s => s.Length))
            if (kept.Count == 0 || s.Start >= kept[^1].Start + kept[^1].Length) kept.Add(s);
        return kept;
    }

    public bool Fits { get; init; } = true;

    public bool EventInputFits(string form, string sentence) => Fits;

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        Classifications += pairs.Count;
        Asked.AddRange(pairs);
        return pairs.Select(p => (IReadOnlyDictionary<string, float>)events
            .Where(e => e.Mention == p.Mention && p.Sentence.Contains(e.Word, StringComparison.Ordinal))
            .GroupBy(e => e.Label).ToDictionary(g => g.Key, g => g.Max(e => e.P))).ToList();
    }

    private static IEnumerable<int> Occurrences(string text, string s)
    {
        for (var i = text.IndexOf(s, StringComparison.Ordinal); i >= 0; i = text.IndexOf(s, i + s.Length, StringComparison.Ordinal)) yield return i;
    }
}
