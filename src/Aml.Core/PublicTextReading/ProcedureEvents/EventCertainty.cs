using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

/// <summary>How sure the report is of an event: stated, negated, hedged or requested (watchlist-and-adverse-information.md#news-digest).</summary>
internal static class EventCertainty
{
    internal const int CueWindow = 200;

    internal static readonly string[] Contrasts = ["但", "然而", "不過", "卻", "惟", "只是"];

    private static readonly string[] Conditions = ["若", "如果", "倘若", "假如", "一旦"];

    // A condition (若…，) hedges its own clause and the clauses after it until a contrast (但, 然而 …) ends it.
    public static bool UnderCondition(bool before, string clause)
    {
        var opening = clause.AsSpan().TrimStart();
        return SentenceText.StartsWithAny(opening, Conditions) || (before && !SentenceText.StartsWithAny(opening, Contrasts));
    }

    // 是否, 未必 and 不排除 ask rather than deny; a request to the court is REQUESTED until granted or refused. Within
    // CueWindow characters, so a clause is not rescanned per keyword.
    public static NewsCertainty Of(string clause, Match m, int modalEnd, bool underCondition)
    {
        var from = Math.Max(0, m.Index - CueWindow);
        var to = Math.Min(clause.Length, m.Index + m.Length + CueWindow);
        var before = clause.AsSpan(from, m.Index - from);
        var after = clause.AsSpan(m.Index + m.Length, to - m.Index - m.Length);
        var requested = !m.Value.StartsWith(EventWords.SummaryJudgmentRequest, StringComparison.Ordinal)
            && (m.Value == EventWords.DetentionRequest || before.Contains(EventWords.Request, StringComparison.Ordinal) || after.Contains(EventWords.Request, StringComparison.Ordinal));
        if (requested && clause.AsSpan(from, to - from).ContainsAny(Refused)) return NewsCertainty.Negated;
        var bare = SentenceText.WithoutPassive(before);
        if (bare.EndsWith(EventWords.Whether, StringComparison.Ordinal) || before.Contains(EventWords.NotNecessarily, StringComparison.Ordinal) || before.Contains(EventWords.NotRuledOut, StringComparison.Ordinal))
            return NewsCertainty.Hedged;
        if (SentenceText.EndsWithAny(bare, Denials) || SentenceText.Negated(clause, m.Index)) return NewsCertainty.Negated;
        if (modalEnd <= m.Index || underCondition) return NewsCertainty.Hedged;
        return requested && !after.ContainsAny(Granted) ? NewsCertainty.Requested : NewsCertainty.Stated;
    }

    private static readonly string[] Denials = ["不予", "不得", "免予", "無須", "不准"];

    /// <summary>Words that leave a step doubtful (negated, refused, asked for, intended or conditional); a rule adds its own.</summary>
    internal const string DoubtWords = "不|未|無|非|否|沒|免|拒|請|擬|將|若|可能";

    private static readonly SearchValues<string> Granted = SearchValues.Create(["獲准", "裁准", "准予", "裁定羈押"], StringComparison.Ordinal);
    private static readonly SearchValues<string> Refused = SearchValues.Create(["駁回", "未獲准", "不准", "無保請回"], StringComparison.Ordinal);
}
