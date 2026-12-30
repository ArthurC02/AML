using Aml.Core.IdentityAdjudication.PairEvidence.Parameters;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal static class BirthDateComparison
{
    internal static bool IsBeyondTolerance(PartialDate dob, PartialDate other) => dob.IsMoreThanYearsApart(other, IdentityParameters.DobToleranceYears);

    internal static Evidence? WithinTolerance(PartialDate dob, IReadOnlyList<PartialDate> profileDobs)
    {
        var near = profileDobs.Where(d => !IsBeyondTolerance(dob, d)).OrderByDescending(d => d.Precision).ToList();
        if (near.Count == 0) return null;
        if (AreScattered(profileDobs))
            return new(EvidenceGroup.DateOfBirth, Direction.Neutral, ComparisonStatus.Partial, Strength.None, Findings.ProfileMultipleDob);
        var d = near[0];
        var apart = dob.Precision == DatePrecision.Day && d.Precision == DatePrecision.Day
            ? EvidenceNoteWords.DaysApart(Math.Abs(dob.LatestDay.DayNumber - d.LatestDay.DayNumber))
            : EvidenceNoteWords.BirthYearsApart(Math.Abs(dob.Year - d.Year));
        return new(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Partial, Strength.Low, ReasonCodes.DobAgreesWithinTolerance,
            EvidenceNoteWords.WithinTolerance(dob, d, apart));
    }

    internal static Evidence? CalendarYearPattern(PartialDate dob, IReadOnlyList<PartialDate> profileDobs)
    {
        if (dob.Precision != DatePrecision.Day || profileDobs.Where(d => d.Precision == DatePrecision.Day && d.Month == dob.Month && d.Day == dob.Day
            && EvidenceBuilder.CalendarYearOffsets.Contains(Math.Abs(d.Year - dob.Year))).OrderBy(d => d.Year).ToList() is not [var d, ..]) return null;
        return new(EvidenceGroup.DateOfBirth, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, ReasonCodes.DobCalendarYearPattern,
            EvidenceNoteWords.CalendarYearPattern(dob, d, Math.Abs(d.Year - dob.Year)));
    }

    internal static Evidence Conflict(PartialDate dob, IReadOnlyList<PartialDate> profileDobs)
    {
        var bothFullDates = dob.Precision == DatePrecision.Day && profileDobs.Any(d => d.Precision == DatePrecision.Day);
        return new(EvidenceGroup.DateOfBirth, Direction.Conflict, ComparisonStatus.Conflict, Strength.None,
            bothFullDates ? ReasonCodes.FullDobConflict : ReasonCodes.DobConflict);
    }

    internal static ComparisonStatus AgreedStatus(DatePrecision agreedPrecision) =>
        agreedPrecision == DatePrecision.Day ? ComparisonStatus.Exact : ComparisonStatus.Partial;

    internal static Strength SupportStrength(DatePrecision agreedPrecision) => agreedPrecision switch
    {
        DatePrecision.Day => Strength.High,
        DatePrecision.Month => Strength.Medium,
        _ => Strength.Low,
    };

    internal static bool AreScattered(SourceProfile profile) => AreScattered(WithoutCovered(profile.DatesOfBirth));

    internal static bool AreScattered(IReadOnlyList<PartialDate> dobs) =>
        dobs.Count >= IdentityParameters.ScatteredDobCount
        || dobs.Count > 1 && dobs.Max(d => d.Year) - dobs.Min(d => d.Year) > IdentityParameters.ScatteredDobSpanYears;

    internal static List<PartialDate> WithoutCovered(IEnumerable<PartialDate> dates)
    {
        var distinct = dates.Distinct().ToList();
        return distinct.Where(d => !distinct.Exists(x => x.Precision > d.Precision && d.AgreesWith(x))).ToList();
    }

    internal static DatePrecision? AgreedPrecision(PartialDate dob, IEnumerable<PartialDate> dates)
    {
        var agreeing = dates.Where(dob.AgreesWith).ToList();
        return agreeing.Count == 0 ? null : (DatePrecision)Math.Min((int)dob.Precision, (int)agreeing.Max(d => d.Precision));
    }
}
