using Aml.Core.IdentityAdjudication.PairEvidence.Parameters;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

public static class NewsStatedCheck
{
    internal static NewsStated WithRealBirthDates(NewsStated read, DateOnly asOf, List<Finding> findings) => read with
    {
        Identifiers = [.. read.Identifiers.Where(i => i.Kind != NewsIdentifierKind.BirthDate || KeepBirthDate(i.Text, asOf, findings))],
    };

    private static bool KeepBirthDate(string? text, DateOnly asOf, List<Finding> findings)
    {
        var date = text is null ? null : NewsBirthDates.Parse(text);
        if (date is { } d && d.IsRealDate(asOf)) return true;
        findings.Add(Finding.Of(date is null ? Findings.Unparseable : Findings.DateAfterAnalysisDate, "statedBirthDate"));
        return false;
    }

    internal static Evidence? CheckBirthDate(ScreenedSubject subject, SourceProfile profile, IReadOnlyList<ReadItem> news)
    {
        var stated = StatedBirthDates(news);
        if (stated.Count == 0) return null;
        var written = EvidenceNoteWords.Dates(stated);
        if (subject.DateOfBirth is not { } dob)
            return new(EvidenceGroup.StatedBirthDate, Direction.Neutral, ComparisonStatus.SubjectMissing, Strength.None, null, EvidenceNoteWords.NewsBirthDates(written),
                SourcesStating(news, _ => true));

        bool Near(PartialDate d) => !dob.IsMoreThanYearsApart(d, IdentityParameters.DobToleranceYears);
        var profileAgrees = EvidenceBuilder.DateOfBirthEvidence(subject, profile).IsSupport;
        var note = EvidenceNoteWords.NewsBirthDatesBeside(written, dob);
        if (BirthDateComparison.AgreedPrecision(dob, stated) is not { } precision)
            return Differing(profileAgrees, withinTolerance: profile.ProfileKey.IsOfDocument ? stated.Exists(Near) : stated.TrueForAll(Near)) with { Note = note, Sources = SourcesStating(news, d => !dob.AgreesWith(d)) };
        return BirthDateComparison.AreScattered(stated)
            ? Neutral(StatusAt(precision), ReasonCodes.NewsBirthDateAmbiguous) with { Note = note, Sources = SourcesStating(news, _ => true) }
            : Agreeing(precision, profileAgrees) with { Note = note, Sources = SourcesStating(news, dob.AgreesWith) };
    }

    private static Evidence Differing(bool profileAgrees, bool withinTolerance)
    {
        if (withinTolerance) return Neutral(ComparisonStatus.Partial, ReasonCodes.StatedBirthDateWithinTolerance);
        return profileAgrees
            ? Neutral(ComparisonStatus.Uncertain, ReasonCodes.NewsBirthDateDifference)
            : new(EvidenceGroup.StatedBirthDate, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.NewsBirthDateDifference);
    }

    private static Evidence Agreeing(DatePrecision precision, bool profileAgrees)
    {
        if (profileAgrees) return Neutral(StatusAt(precision), ReasonCodes.NewsBirthDateAgrees);
        return new(EvidenceGroup.StatedBirthDate, Direction.Support, StatusAt(precision), precision == DatePrecision.Day ? Strength.Medium : Strength.Low,
            ReasonCodes.NewsBirthDateAgrees);
    }

    private static Evidence Neutral(ComparisonStatus status, string detail) => new(EvidenceGroup.StatedBirthDate, Direction.Neutral, status, Strength.None, detail);

    private static ComparisonStatus StatusAt(DatePrecision precision) => precision == DatePrecision.Day ? ComparisonStatus.Exact : ComparisonStatus.Partial;

    private static IReadOnlyList<string> SourcesStating(IReadOnlyList<ReadItem> news, Func<PartialDate, bool> test) =>
        [.. news.Where(n => BirthDateTexts([n]).Select(NewsBirthDates.Parse).OfType<PartialDate>().Any(test)).Select(n => n.SourceId).Distinct(StringComparer.Ordinal)];

    internal static List<PartialDate> StatedBirthDates(IReadOnlyList<ReadItem> news) =>
        MostPrecise(BirthDateTexts(news));

    internal static List<PartialDate> FullFormBirthDates(IReadOnlyList<ReadItem> news, DateOnly asOf) =>
        MostPrecise(news.SelectMany(n => n.Stated.FullFormBirthDates), asOf);

    private static List<PartialDate> MostPrecise(IEnumerable<string> texts, DateOnly? asOf = null) =>
        BirthDateComparison.WithoutCovered(texts.Select(NewsBirthDates.Parse).OfType<PartialDate>().Where(d => d.IsRealDate(asOf)));

    internal static Evidence? CheckGender(ScreenedSubject subject, SourceProfile profile, IReadOnlyList<ReadItem> news)
    {
        const EvidenceGroup group = EvidenceGroup.StatedGender;
        if (subject.Gender is not { } gender || NewsGenders.OnlyStated(news.SelectMany(n => n.Stated.Identifiers)) is not { } stated) return null;
        var note = EvidenceNoteWords.NewsGender(stated == Gender.Male ? IdentifierWords.Male : IdentifierWords.Female);
        IReadOnlyList<string> sources = [.. news.Where(n => NewsGenders.Stated(n.Stated.Identifiers).Any()).Select(n => n.SourceId).Distinct(StringComparer.Ordinal)];
        if (stated == gender)
            return new(group, Direction.Neutral, ComparisonStatus.Exact, Strength.None, ReasonCodes.NewsGenderAgrees, note, sources);
        return profile.Gender == gender
            ? new(group, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, ReasonCodes.NewsGenderDifference, note, sources)
            : new(group, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.NewsGenderDifference, note, sources);
    }

    private static IEnumerable<string> BirthDateTexts(IEnumerable<ReadItem> news) =>
        news.SelectMany(n => n.Stated.Identifiers).Where(i => i.Kind == NewsIdentifierKind.BirthDate && !string.IsNullOrEmpty(i.Text)).Select(i => i.Text!);
}
