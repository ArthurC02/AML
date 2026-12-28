using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Digest;

public static class ArticlePassages
{
    public const int MaxChars = 4000;
    internal const string Skipped = "\n…\n";

    public static string Of(IReadOnlyList<ReadArticle> readings)
    {
        var (news, text) = (readings[0].News, readings[0].Text);
        if (text.Length <= MaxChars) return text;
        var (left, kept, sentences) = (MaxChars, new SortedSet<int>(), news.Sentences().ToList());
        foreach (var i in Wanted(sentences, readings).Distinct().Where(i => sentences[i].Text.Written.Length < left))
        {
            kept.Add(i);
            left -= sentences[i].Text.Written.Length + 1;
        }
        return kept.Count == 0 ? TextCharacters.Head(text, MaxChars) : string.Concat(kept.Select(i => (i == 0 || kept.Contains(i - 1) ? "" : Skipped) + WithItsEnd(text, sentences[i])));
    }

    private static IEnumerable<int> Wanted(List<NewsSentence> sentences, IReadOnlyList<ReadArticle> readings)
    {
        var quotes = readings.SelectMany(r => r.Events).Select(e => e.Quote).ToHashSet(StringComparer.Ordinal);
        var names = readings.SelectMany(r => r.People).Select(p => p.Name).Distinct(StringComparer.Ordinal).ToList();
        var all = Enumerable.Range(0, sentences.Count).ToList();
        var ofEvents = all.Where(i => quotes.Contains(sentences[i].Quote));
        var ofPersons = all.Where(i => names.Exists(name => sentences[i].Text.Written.Contains(name, StringComparison.Ordinal)));
        return [0, .. ofEvents.Concat(ofPersons).SelectMany(i => new[] { i, i - 1, i + 1 }).Where(i => i >= 0 && i < sentences.Count), .. all];
    }

    private static string WithItsEnd(string text, NewsSentence sentence) =>
        text[sentence.Start..Math.Min(text.Length, sentence.Start + sentence.Text.Written.Length + 1)];
}
