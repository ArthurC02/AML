namespace Aml.Core.PublicTextReading.Stages;

/// <summary>Whose a sentence or a clause of a news report is; never what that means for the stage (<see cref="ReportRules"/>).</summary>
internal static class ReportForm
{
    /// <summary>A sentence naming the person is theirs; outside a judgment that names them only as a bystander, so is every other.</summary>
    internal static SentenceScope Scope(string news, int start, int length, IReadOnlyList<string> names, bool bystander)
    {
        var sentence = news.Substring(start, length);
        var own = StageText.MentionsAnyName(sentence, names);
        return new(sentence, own, own || !bystander);
    }

    internal static bool IsMine(string clause, IReadOnlyList<string> names) => StageText.MentionsAnyName(clause, names);

    /// <summary>A clause ending with 宣判 is read with the next (今日宣判，張文華無罪 is one ruling); Clause is the clause as written.</summary>
    internal static IEnumerable<(string Read, string Clause)> Clauses(string news, int start, int length)
    {
        string? pronounced = null;
        foreach (var (at, size) in StageText.Spans(news, start, length, StageText.ClauseEnds))
        {
            var clause = news.Substring(at, size);
            yield return (pronounced + clause, clause);
            pronounced = clause.EndsWith(StageGlossary.Pronounced, StringComparison.Ordinal) ? clause : null;
        }
    }

    internal static bool OpensOnOther(string clause) => StageText.StartsWithAny(clause.AsSpan().TrimStart(), StageGlossary.OtherPersonOpeners);
}
