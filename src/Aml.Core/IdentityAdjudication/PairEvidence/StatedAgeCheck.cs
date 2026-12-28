using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Ages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

public static class StatedAgeCheck
{
    public static Evidence? Check(ScreenedPair pair, bool fullFormsOnly = false) => Check(pair.Subject, PairTexts.Items(pair), fullFormsOnly);

    internal static IEnumerable<string> InvalidAges(IReadOnlyList<ReadItem> news) =>
        news.SelectMany(n => Enumerable.Repeat($"{Findings.Unparseable}:statedAge", Math.Max(0, n.Stated.InvalidAges)));

    internal static Evidence? Check(ScreenedSubject s, IReadOnlyList<ReadItem> news, bool fullFormsOnly = false)
    {
        var compared = Compared(s, news, fullFormsOnly).ToList();
        var read = compared.Select(a => a.Evidence).ToList();
        if (read.Count == 0) return null;
        var stands = read.FirstOrDefault(e => e.Status == ComparisonStatus.Conflict) ?? read.FirstOrDefault(e => e.Status == ComparisonStatus.Exact) ?? read[0];
        var notes = read.Select(e => e.Note).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        IReadOnlyList<string> sources = [.. compared.Where(a => a.Evidence.Status == stands.Status).Select(a => a.SourceId).Distinct(StringComparer.Ordinal)];
        return (notes.Count <= 1 ? stands : stands with { Note = EvidenceNoteWords.Joined(notes) }) with { Sources = sources };
    }

    internal static bool HoldsOpen(ScreenedSubject s, IReadOnlyList<ReadItem> news) =>
        Compared(s, news, fullFormsOnly: false).Any(a => a.Evidence.Status == ComparisonStatus.Exact);

    internal static bool Concludes(ScreenedSubject s, SourceProfile p, IReadOnlyList<ReadItem> news) =>
        StatedAges.SearchesEveryName(p.Names) && !HoldsOpen(s, news)
        && Compared(s, news, fullFormsOnly: true).Any(a => !a.Age.Uncertain && a.Evidence.Status == ComparisonStatus.Conflict);

    private readonly record struct ComparedAge(Evidence Evidence, StatedAge Age, string SourceId);

    private static IEnumerable<ComparedAge> Compared(ScreenedSubject s, IReadOnlyList<ReadItem> news, bool fullFormsOnly) =>
        news.SelectMany(n => (fullFormsOnly ? n.Stated.FullFormAges : n.Stated.Ages).Select(a => new ComparedAge(Compare(s, n.Item, a), a, n.SourceId)));

    private static Evidence Compare(ScreenedSubject s, NewsItem news, StatedAge age)
    {
        var stated = age.Upper is { } upper && upper > age.Age ? $"{age.Age}–{upper}" : $"{age.Age}";
        if (age.StatedAtEventTime)
            return NotComparable(EvidenceNoteWords.AgeAtEventTime(stated));
        if (s.DateOfBirth is not { Precision: DatePrecision.Day } dob || news.PublishedOn is not { Precision: DatePrecision.Day } at)
            return NotComparable(s.DateOfBirth is { } partial && news.PublishedOn is { } on && partial.MaxAgeAt(on) >= 0
                ? EvidenceNoteWords.AgeWithinRange(stated, on, AgeRange(partial, on))
                : EvidenceNoteWords.AgeNotConvertible(stated));

        var exactAge = dob.MaxAgeAt(at);
        var note = EvidenceNoteWords.AgeAtReport(stated, at, exactAge);
        return !BirthsBeyondTolerance(dob, age, at)
            ? new Evidence(EvidenceGroup.StatedAge, Direction.Neutral, ComparisonStatus.Exact, Strength.None, ReasonCodes.AgeCompatibleAtReport, note)
            : new Evidence(EvidenceGroup.StatedAge, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.AgeDifferenceAtReport, note);
    }

    private static bool BirthsBeyondTolerance(PartialDate dob, StatedAge age, PartialDate at)
    {
        const int years = EvidenceBuilder.DobToleranceYears;
        var (on, born, high) = (at.LatestDay, dob.LatestDay, age.Upper ?? age.Age);
        if (high + 1 >= on.Year) return false;
        var (earliest, latest) = (on.AddYears(-(high + 1)).AddDays(1), on.AddYears(-age.Age));
        return born > latest.AddYears(years) || earliest > born.AddYears(years);
    }

    private static Evidence NotComparable(string note) =>
        new(EvidenceGroup.StatedAge, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, ReasonCodes.AgeNotComparable, note);

    internal static string AgeRange(PartialDate dob, PartialDate at)
    {
        var max = dob.MaxAgeAt(at);
        var min = Math.Max(0, dob.MinAgeAt(at));
        return EvidenceNoteWords.Ages(min, max);
    }
}
