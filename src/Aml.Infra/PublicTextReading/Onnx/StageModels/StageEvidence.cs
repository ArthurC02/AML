using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Infra.PublicTextReading.Onnx.StageModels;

internal sealed partial class StageEvidence(string text, IReadOnlyList<string> forms)
{
    private const int HeadChars = 60;
    internal const string Open = "[unused1]", Close = "[unused2]";

    internal string Within(int budget, Func<string, int> tokens)
    {
        var units = Units();
        var marks = Marks();
        var pieces = units.Select(u => Render(u, marks)).ToList();
        var lengths = pieces.Select(p => tokens(p) + 1).ToList();
        var chosen = Enumerable.Range(0, units.Count).ToList();
        if (lengths.Sum() > budget) chosen = WithinBudget(lengths, budget);
        return string.Concat(chosen.Select((unit, i) => (i == 0 ? "" : Gap(units[chosen[i - 1]].End, units[unit].Start)) + pieces[unit]));
    }

    private List<(int Start, int End)> Units()
    {
        var sentences = Sentences();
        var head = CharsOfRunes(HeadChars);
        return [(0, head), .. KeptSentences(sentences).Select(i => sentences[i]).Where(s => s.End > head).Select(s => (Math.Max(s.Start, head), s.End))];
    }

    private SortedSet<int> KeptSentences(List<(int Start, int End)> sentences)
    {
        var own = Enumerable.Range(0, sentences.Count).Where(i => HoldsAForm(sentences[i])).ToList();
        var next = own.Select(i => i + 1).Where(i => i < sentences.Count && !NamesAPerson(text[sentences[i].Start..sentences[i].End], forms));
        return [.. own, .. next];
    }

    private bool HoldsAForm((int Start, int End) sentence) =>
        forms.Any(f => text.AsSpan(sentence.Start, sentence.End - sentence.Start).Contains(f, StringComparison.Ordinal));

    private string Gap(int from, int to)
    {
        if (to <= from) return "";
        return string.IsNullOrWhiteSpace(text[from..to]) ? " " : "…";
    }

    internal static List<int> WithinBudget(List<int> lengths, int budget)
    {
        List<int> chosen = [0];
        var used = lengths[0];
        for (var i = 1; i < lengths.Count && used + lengths[i] <= 0.6 * budget; i++)
        {
            chosen.Add(i); used += lengths[i];
        }
        var tail = new List<int>();
        for (var i = lengths.Count - 1; i > chosen[^1] && used + lengths[i] <= budget; i--)
        {
            tail.Insert(0, i); used += lengths[i];
        }
        chosen.AddRange(tail);
        return chosen;
    }

    internal static bool NamesAPerson(string sentence, IReadOnlyList<string> forms) =>
        forms.Any(f => sentence.Contains(f, StringComparison.Ordinal))
        || Accused().Matches(sentence).Any(m => Surnames.IsCommonSurname(m.Groups["surname"].Value[0]));

    private List<(int Start, int End)> Sentences()
    {
        var sentences = new List<(int, int)>();
        var i = 0;
        while (i < text.Length) i = text[i] == '\n' ? i + 1 : ReadSentence(i, sentences);
        return sentences;
    }

    private int ReadSentence(int start, List<(int, int)> sentences)
    {
        var i = start;
        while (i < text.Length && text[i] != '\n' && !TextCharacters.IsSentenceEnd(text[i])) i++;
        if (i < text.Length && TextCharacters.IsSentenceEnd(text[i])) i++;
        if (!string.IsNullOrWhiteSpace(text[start..i])) sentences.Add((start, i));
        return i;
    }

    private List<(int Start, int End)> Marks()
    {
        var candidates = new List<(int Start, int End)>();
        foreach (var f in forms) AddOccurrences(f, candidates);
        var taken = new List<(int Start, int End)>();
        foreach (var c in candidates.OrderByDescending(c => c.End - c.Start).ThenBy(c => c.Start)) TakeUnlessOverlapping(taken, c);
        return [.. taken.OrderBy(t => t.Start)];
    }

    private void AddOccurrences(string form, List<(int Start, int End)> spans)
    {
        for (var at = text.IndexOf(form, StringComparison.Ordinal); at >= 0; at = text.IndexOf(form, at + 1, StringComparison.Ordinal))
            spans.Add((at, at + form.Length));
    }

    private static void TakeUnlessOverlapping(List<(int Start, int End)> taken, (int Start, int End) c)
    {
        if (!taken.Any(t => c.Start < t.End && t.Start < c.End)) taken.Add(c);
    }

    private string Render((int Start, int End) unit, List<(int Start, int End)> marks)
    {
        var b = new StringBuilder();
        var at = unit.Start;
        foreach (var (s, e) in marks.Where(m => unit.Start <= m.Start && m.End <= unit.End))
        {
            b.Append(text, at, s - at).Append(Open).Append(text, s, e - s).Append(Close);
            at = e;
        }
        return b.Append(text, at, unit.End - at).ToString();
    }

    private int CharsOfRunes(int n)
    {
        var at = 0;
        var runes = text.EnumerateRunes();
        while (n-- != 0 && runes.MoveNext()) at += runes.Current.Utf16SequenceLength;
        return at;
    }

    [GeneratedRegex(@"(?:被告|嫌犯|犯嫌|嫌疑人|嫌疑犯)\s*(?<surname>\p{IsCJKUnifiedIdeographs})")]
    private static partial Regex Accused();
}
