using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal static class EventCertainty
{
    internal const int CueWindow = 200;

    internal static readonly string[] Contrasts = ["但", "然而", "不過", "卻", "惟", "只是"];

    private static readonly string[] Conditions = ["若", "如果", "倘若", "假如", "一旦"];

    public static bool UnderCondition(bool before, string clause)
    {
        var opening = clause.AsSpan().TrimStart();
        return SentenceText.StartsWithAny(opening, Conditions) || (before && !SentenceText.StartsWithAny(opening, Contrasts));
    }

    public static NewsCertainty Of(NewsClause read, Match m)
    {
        var clause = read.Blanked;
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
        if (read.ModalEnd <= m.Index || read.UnderCondition) return NewsCertainty.Hedged;
        return requested && !after.ContainsAny(Granted) ? NewsCertainty.Requested : NewsCertainty.Stated;
    }

    private static readonly string[] Denials = ["不予", "不得", "免予", "無須", "不准"];

    internal const string DoubtWords = "不|未|無|非|否|沒|免|拒|請|擬|將|若|可能";

    private static readonly SearchValues<string> Granted = SearchValues.Create(["獲准", "裁准", "准予", "裁定羈押"], StringComparison.Ordinal);
    private static readonly SearchValues<string> Refused = SearchValues.Create(["駁回", "未獲准", "不准", "無保請回"], StringComparison.Ordinal);
}
