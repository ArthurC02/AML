using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Wording;

namespace Aml.Core.PublicTextReading.Stages.Forms;

internal static class ReportForm
{
    internal static SentenceScope Scope(string news, int start, int length, IReadOnlyList<string> names, bool bystander)
    {
        var sentence = news.Substring(start, length);
        var own = SentenceText.MentionsAnyName(sentence, names);
        return new(sentence, own, own || !bystander);
    }

    internal static IEnumerable<(string Read, string Clause)> Clauses(string news, int start, int length)
    {
        string? pronounced = null;
        foreach (var (at, size) in SentenceText.Spans(news, start, length, SentenceText.ClauseEnds))
        {
            var clause = news.Substring(at, size);
            yield return (pronounced + clause, clause);
            pronounced = clause.EndsWith(StageGlossary.Pronounced, StringComparison.Ordinal) ? clause : null;
        }
    }

    internal static bool OpensOnOther(string clause) => SentenceText.StartsWithAny(clause.AsSpan().TrimStart(), StageGlossary.OtherPersonOpeners);
}
