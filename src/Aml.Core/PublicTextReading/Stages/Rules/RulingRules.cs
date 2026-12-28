using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Forms;
using Aml.Core.PublicTextReading.Stages.Wording;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading.Stages.Rules;

internal static class RulingRules
{
    internal static LegalStage? OrderUnderHeading(RulingText t) => Outcome(t, t.Block);

    internal static LegalStage? WholeRelease(RulingText t) => t.Release && t.HasHeading ? Outcome(t, t.All) : null;

    internal static LegalStage? ProceedsConfiscated(RulingText t) =>
        t.Release && t.HasHeading && CjkText.Sentences(t.OrderText)
            .Any(s => SentenceText.ContainsAny(s, StageGlossary.Confiscation) && !StagePatterns.NotTheirProceeds().IsMatch(s)
                && t.Own.Exists(n => n != StageGlossary.Defendant && ProceedsOf(s, n)))
            ? LegalStage.Convicted : null;

    internal static LegalStage? SentencedByRowNumber(RulingText t)
    {
        if (!t.Release) return null;
        var numbers = RulingForm.AfterNames(t).Select(i => StagePatterns.RowNumber().Match(t.WholeText, i)).Where(m => m.Success).Select(m => Number(m.Groups[1])).ToHashSet();
        if (numbers.Count == 0) return null;
        var ruling = t.HasHeading ? t.OrderText : t.WholeText;
        return CjkText.Sentences(ruling)
            .Where(s => StagePatterns.OrderSentence().IsMatch(s) && !StagePatterns.NotThisOrder().IsMatch(s)).SelectMany(s => StagePatterns.NumberedRows().Matches(s))
            .Any(r => Number(r.Groups[1]) is var low && (r.Groups[2].Success ? Number(r.Groups[2]) : low) is var high && numbers.Any(n => n >= low && n <= high))
            ? LegalStage.Convicted : null;

        static int Number(Group g) => int.Parse(g.Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static LegalStage? Outcome(RulingText t, string[] rows)
    {
        LegalStage? read = null;
        using var said = RulingForm.SaidOfPerson(t, rows).GetEnumerator();
        while (read != LegalStage.Convicted && said.MoveNext()) read = SentenceOutcome(said.Current) ?? read;
        return read;
    }

    private static LegalStage? SentenceOutcome(string said)
    {
        if (StagePatterns.OrderSentence().IsMatch(said)) return LegalStage.Convicted;
        return StagePatterns.RevokedAcquittal().Replace(said, "").Contains(StageGlossary.Acquitted, StringComparison.Ordinal) ? LegalStage.Acquitted : null;
    }

    private static bool ProceedsOf(string sentence, string name)
    {
        var afters = StageGlossary.ProceedsAfterName;
        var i = 0;
        while (i < afters.Length && !sentence.Contains(name + afters[i], StringComparison.OrdinalIgnoreCase)) i++;
        return i < afters.Length;
    }
}
