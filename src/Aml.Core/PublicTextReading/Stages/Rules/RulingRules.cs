using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Forms;
using Aml.Core.PublicTextReading.Stages.Wording;

namespace Aml.Core.PublicTextReading.Stages.Rules;

/// <summary>The readers of <see cref="RulingReading"/>: each gives the stage, or null when it does not speak.</summary>
internal static class RulingRules
{
    internal static LegalStage? OrderUnderHeading(RulingText t) => Outcome(t, t.Block);

    // A release also gives the outcome in its opening and reasons; one with no heading was read whole already.
    internal static LegalStage? WholeRelease(RulingText t) => t.Release && t.HasHeading ? Outcome(t, t.All) : null;

    // Proceeds are taken from the person convicted, also where the order rules on nothing else of theirs.
    internal static LegalStage? ProceedsConfiscated(RulingText t) =>
        t.Release && t.HasHeading && SentenceText.Sentences(t.OrderText)
            .Any(s => SentenceText.ContainsAny(s, StageGlossary.Confiscation) && !StagePatterns.NotTheirProceeds().IsMatch(s)
                && t.Own.Exists(n => n != StageGlossary.Defendant && ProceedsOf(s, n)))
            ? LegalStage.Convicted : null;

    // A large case sentences its defendants by number (各處有期徒刑7年（編號1）); the person's number (李小四（編號2）) in a
    // sentencing sentence of the order is their conviction, not in one that also acquits or speaks of an appeal.
    internal static LegalStage? SentencedByRowNumber(RulingText t)
    {
        if (!t.Release) return null;
        var numbers = RulingForm.AfterNames(t).Select(i => StagePatterns.RowNumber().Match(t.WholeText, i)).Where(m => m.Success).Select(m => Number(m.Groups[1])).ToHashSet();
        return numbers.Count > 0 && SentenceText.Sentences(t.HasHeading ? t.OrderText : t.WholeText)
            .Where(s => StagePatterns.OrderSentence().IsMatch(s) && !StagePatterns.NotThisOrder().IsMatch(s)).SelectMany(s => StagePatterns.NumberedRows().Matches(s))
            .Any(r => Number(r.Groups[1]) is var low && (r.Groups[2].Success ? Number(r.Groups[2]) : low) is var high && numbers.Any(n => n >= low && n <= high))
            ? LegalStage.Convicted : null;

        static int Number(Group g) => int.Parse(g.Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    // A sentence in any part makes CONVICTED, else an acquittal ACQUITTED.
    private static LegalStage? Outcome(RulingText t, string[] rows)
    {
        LegalStage? read = null;
        using var said = RulingForm.SaidOfPerson(t, rows).GetEnumerator();
        while (read != LegalStage.Convicted && said.MoveNext()) read = SentenceOutcome(said.Current) ?? read;
        return read;
    }

    private static LegalStage? SentenceOutcome(string said) =>
        StagePatterns.OrderSentence().IsMatch(said) ? LegalStage.Convicted
        // 無罪部分…撤銷 names a part of the judgment below, not an outcome.
        : StagePatterns.RevokedAcquittal().Replace(said, "").Contains(StageGlossary.Acquitted, StringComparison.Ordinal) ? LegalStage.Acquitted
        : null;

    private static bool ProceedsOf(string sentence, string name)
    {
        var afters = StageGlossary.ProceedsAfterName;
        var i = 0;
        while (i < afters.Length && !sentence.Contains(name + afters[i], StringComparison.OrdinalIgnoreCase)) i++;
        return i < afters.Length;
    }
}
