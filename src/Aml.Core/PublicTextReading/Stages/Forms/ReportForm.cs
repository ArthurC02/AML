using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Wording;

namespace Aml.Core.PublicTextReading.Stages.Forms;

internal static class ReportForm
{
    internal static SentenceScope Scope(string sentence, IReadOnlyList<string> names, bool bystander)
    {
        var own = SentenceText.MentionsAnyName(sentence, names);
        return new(sentence, own, own || !bystander, bystander);
    }

    internal static IEnumerable<(string Read, string Clause)> Clauses(string sentence)
    {
        string? pronounced = null;
        foreach (var (at, size) in SentenceText.Spans(sentence, SentenceText.ClauseEnds))
        {
            var clause = sentence.Substring(at, size);
            yield return (pronounced + clause, clause);
            pronounced = clause.EndsWith(StageGlossary.Pronounced, StringComparison.Ordinal) ? clause : null;
        }
    }

    internal static bool OpensOnOther(string clause) => SentenceText.StartsWithAny(clause.AsSpan().TrimStart(), StageGlossary.OtherPersonOpeners);
}
