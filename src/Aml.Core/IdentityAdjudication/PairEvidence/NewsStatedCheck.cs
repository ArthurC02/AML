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
        bool Differs(PartialDate d) => !dob.AgreesWith(d);
        var profileAgrees = EvidenceBuilder.DateOfBirthEvidence(subject, profile).IsSupport;
        var note = EvidenceNoteWords.NewsBirthDatesBeside(written, dob);
        if (BirthDateComparison.AgreedPrecision(dob, stated) is not { } precision)
            return Differing(profileAgrees, withinTolerance: profile.ProfileKey.IsOfDocument ? stated.Exists(Near) : stated.TrueForAll(Near)) with { Note = note, Sources = SourcesStating(news, Differs) };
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
        [.. news.Where(n => Values([n], NewsIdentifierKind.BirthDate).Select(NewsBirthDates.Parse).OfType<PartialDate>().Any(test)).Select(n => n.SourceId).Distinct(StringComparer.Ordinal)];

    internal static List<PartialDate> StatedBirthDates(IReadOnlyList<ReadItem> news) =>
        MostPrecise(Values(news, NewsIdentifierKind.BirthDate));

    internal static List<PartialDate> FullFormBirthDates(IReadOnlyList<ReadItem> news, DateOnly asOf) =>
        MostPrecise(news.SelectMany(n => n.Stated.FullFormBirthDates), asOf);

    private static List<PartialDate> MostPrecise(IEnumerable<string> texts, DateOnly? asOf = null) =>
        BirthDateComparison.WithoutCovered(texts.Select(NewsBirthDates.Parse).OfType<PartialDate>().Where(d => d.IsRealDate(asOf)));

    internal static Evidence? CheckGender(ScreenedSubject subject, SourceProfile profile, IReadOnlyList<ReadItem> news)
    {
        const EvidenceGroup group = EvidenceGroup.StatedGender;
        if (subject.Gender is not { } gender) return null;
        var stated = Genders(news).Distinct().ToList();
        if (stated.Count != 1) return null;
        var note = EvidenceNoteWords.NewsGender(stated[0]);
        IReadOnlyList<string> sources = [.. news.Where(n => Genders([n]).Any()).Select(n => n.SourceId).Distinct(StringComparer.Ordinal)];
        if ((stated[0] == IdentifierWords.Male ? Gender.Male : Gender.Female) == gender)
            return new(group, Direction.Neutral, ComparisonStatus.Exact, Strength.None, ReasonCodes.NewsGenderAgrees, note, sources);
        return profile.Gender == gender
            ? new(group, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, ReasonCodes.NewsGenderDifference, note, sources)
            : new(group, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.NewsGenderDifference, note, sources);
    }

    private static IEnumerable<char> Genders(IEnumerable<ReadItem> news) =>
        Values(news, NewsIdentifierKind.Gender).Select(t => t[0]).Where(c => c is IdentifierWords.Male or IdentifierWords.Female);

    private static IEnumerable<string> Values(IEnumerable<ReadItem> news, NewsIdentifierKind kind) =>
        news.SelectMany(n => n.Stated.Identifiers).Where(i => i.Kind == kind && !string.IsNullOrEmpty(i.Text)).Select(i => i.Text!);
}
