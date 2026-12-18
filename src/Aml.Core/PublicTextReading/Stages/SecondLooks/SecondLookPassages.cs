using System.Text;
using static Aml.Core.PublicTextReading.Stages.SecondLooks.SecondLookText;

namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

/// <summary>A text's passages retrieved for a fact: sentences with their neighbours ranked by embedding, near a name first, cut to fit.</summary>
internal sealed class SecondLookPassages(string text, IReadOnlyList<string> names, IStageEmbedding embedding)
{
    private readonly Range[] _sentences = SecondLookText.Sentences(text).ToArray();
    private readonly Dictionary<string, float[]> _embeddings = new(StringComparer.Ordinal);

    public IReadOnlyList<string> Names => names;
    public string ReverseNames => string.Join(SecondLookGlossary.NameSeparator, names.Reverse());

    public Passage? Retrieve(string query, string queryNames, HashSet<int> exclude, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var choices = Enumerable.Range(0, _sentences.Length).Where(i => !exclude.Contains(i)).ToArray();
        if (choices.Length == 0) return null;
        // Exclusion affects selection and rendering, not the measured sentence vectors or name proximity.
        var neighbours = choices.ToDictionary(i => i, Neighbours);
        var inputs = choices.Select(i => Input(neighbours[i])).ToArray();
        var question = SecondLookGlossary.QueryPrompt + query.Replace(SecondLookGlossary.NamePlaceholder, queryNames, StringComparison.Ordinal);
        Embed(inputs.Append(question), ct);
        var ranked = choices.Select((i, j) => (Index: i, Score: Dot(_embeddings[inputs[j]], _embeddings[question])))
            .OrderByDescending(x => x.Score).Select(x => x.Index).ToArray();
        var near = ranked.Where(i => neighbours[i].Any(HasName)).Take(SecondLookGlossary.TopPassages).ToArray();
        var selected = near.Length >= SecondLookGlossary.MinNearName ? near : ranked.Take(SecondLookGlossary.TopPassages).ToArray();
        Passage? passage = null;
        for (var keep = selected.Length; keep > 0 && passage is null; keep--) passage = Fitting(selected, keep, neighbours, exclude);
        return passage;
    }

    private int[] Neighbours(int i) => [.. Enumerable.Range(Math.Max(0, i - 1), Math.Min(_sentences.Length - 1, i + 1) - Math.Max(0, i - 1) + 1)];

    private string Input(int[] neighbours) =>
        SecondLookGlossary.PassagePrompt + text[_sentences[neighbours[0]].Start.Value.._sentences[neighbours[^1]].End.Value].ReplaceLineEndings(" ").Replace('\v', ' ');

    private void Embed(IEnumerable<string> inputs, CancellationToken ct)
    {
        var missing = inputs.Distinct(StringComparer.Ordinal).Where(s => !_embeddings.ContainsKey(s)).ToArray();
        if (missing.Length == 0) return;
        var vectors = embedding.Embed(missing, ct);
        if (vectors.Count != missing.Length) throw new InvalidDataException("The stage embedding returned the wrong number of vectors.");
        for (var i = 0; i < missing.Length; i++) _embeddings.Add(missing[i], vectors[i]);
    }

    // The first keep selected sentences with their neighbours, if they fit; the first alone is cut to fit.
    private Passage? Fitting(int[] selected, int keep, Dictionary<int, int[]> neighbours, HashSet<int> exclude)
    {
        var included = selected.Take(keep).SelectMany(i => neighbours[i]).Where(i => !exclude.Contains(i)).Distinct().Order().ToArray();
        var joined = Joined(included);
        var end = Advance(joined, 0, SecondLookGlossary.MaxPassageChars);
        return end < joined.Length && keep > 1 ? null : new(joined[..end], [.. included]);
    }

    private string Joined(int[] included)
    {
        var passage = new StringBuilder();
        var previous = -1;
        foreach (var i in included)
        {
            passage.Append(Gap(previous, i)).Append(text.AsSpan(_sentences[i]));
            previous = i;
        }
        return passage.ToString();
    }

    // Adjacent sentences with nothing between them join with a space; any other gap is marked.
    private string Gap(int previous, int next) =>
        previous == -1 ? ""
        : previous + 1 == next && Trim(text, _sentences[previous].End.Value, _sentences[next].Start.Value) is var gap && gap.Start.Value == gap.End.Value ? " "
        : "…";

    private bool HasName(int i)
    {
        var sentence = text.AsSpan(_sentences[i]);
        var n = 0;
        while (n < names.Count && !sentence.Contains(names[n], StringComparison.Ordinal)) n++;
        return n < names.Count;
    }

    private static float Dot(float[] a, float[] b)
    {
        if (a.Length != b.Length) throw new InvalidDataException("The stage embedding returned vectors of different dimensions.");
        var sum = 0f;
        for (var i = 0; i < a.Length; i++) sum += a[i] * b[i];
        return sum;
    }

    internal sealed record Passage(string Text, HashSet<int> Indices);
}
