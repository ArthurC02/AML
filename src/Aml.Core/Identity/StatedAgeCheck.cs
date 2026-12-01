using Aml.Core.PublicText;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

/// <summary>
/// Age explicitly stated for the Profile person in attached news (identity-adjudication.md, age stated in a source).
/// Compared at the report date by the births the age allows. Within two years of the customer's DOB is compatible, never
/// support; beyond is a conflict, which closes the pair as STATED_DOB_CONFLICT when no other stated value and no Profile DOB
/// says otherwise (<see cref="HardConflictGate"/>).
/// </summary>
public static class StatedAgeCheck
{
    /// <param name="fullFormsOnly">Read only next to a <see cref="IsFullForm"/> name, a Latin one as a whole word: what a
    /// stated value must be read next to before it may conclude (HardConflictGate).</param>
    /// <summary>
    /// Several news items: each is read at its own report date, then one reading stands for them all, as within one item
    /// the first age found does: a compatible age when any item gives one (the pair stays open, a far age elsewhere is in
    /// the note), else a difference when any item gives one, else not comparable. Every item's note is kept.
    /// </summary>
    public static Evidence? Check(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, bool fullFormsOnly = false) =>
        Check(s, p, news, fullFormsOnly, findings: null);

    internal static Evidence? Check(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, bool fullFormsOnly, List<string>? findings)
    {
        Action? invalidAge = findings is null ? null : () => findings.Add($"{Findings.Unparseable}:statedAge");
        var read = news.Select(n => Check(s, p, n, fullFormsOnly, invalidAge)).OfType<Evidence>().ToList();
        if (read.Count <= 1) return read.FirstOrDefault();
        var stands = read.FirstOrDefault(e => e.Status == ComparisonStatus.Exact) ?? read.FirstOrDefault(e => e.Status == ComparisonStatus.Conflict) ?? read[0];
        return stands with { Note = string.Join("；", read.Select(e => e.Note).OfType<string>()) };
    }

    public static Evidence? Check(ScreenedSubject s, SourceProfile p, NewsItem? news, bool fullFormsOnly = false) =>
        Check(s, p, news, fullFormsOnly, invalidAge: null);

    private static Evidence? Check(ScreenedSubject s, SourceProfile p, NewsItem? news, bool fullFormsOnly, Action? invalidAge)
    {
        if (news is null || StatedAges.Find(news.Text, p.Names, fullFormsOnly, invalidAge) is not var (stated, statedAtEventTime))
            return null;
        if (statedAtEventTime)
            return NotComparable($"報導年齡 {stated} 歲（時年，事件當時）；事件日期未知，不與報導日期比較");
        if (s.DateOfBirth is not { Precision: DatePrecision.Day } dob || news.PublishedOn is not { Precision: DatePrecision.Day } at)
            return NotComparable(s.DateOfBirth is { } partial && news.PublishedOn is { } on && partial.MaxAgeAt(on) >= 0
                ? $"報導年齡 {stated} 歲；缺少完整出生日期或報導日期，依報導日期 {on} 可能為 {AgeRange(partial, on)}，不比較"
                : $"報導年齡 {stated} 歲；缺少完整出生日期或報導日期，無法換算");

        var exactAge = dob.MaxAgeAt(at);
        var note = $"報導年齡 {stated} 歲；依報導日期 {at} 推算 {exactAge} 歲";
        // The two-year rule of a birth date, on the births the age allows. Away from 29 February that is a ±2 age difference;
        // at it the two differ by a day.
        return !BirthsMoreThanYearsFrom(dob, stated, at, EvidenceBuilder.DobToleranceYears)
            ? new Evidence(EvidenceGroup.StatedAge, Direction.Neutral, ComparisonStatus.Exact, Strength.None, ReasonCodes.AgeCompatibleAtReport, note)
            : new Evidence(EvidenceGroup.StatedAge, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.AgeDifferenceAtReport, note);
    }

    /// <summary>
    /// Every birth an age stated at a date allows (from the day after the date age + 1 years before to the date age years
    /// before) more than <paramref name="years"/> calendar years from the DOB, as <see cref="PartialDate.IsMoreThanYearsApart"/>
    /// counts years. An age reaching before year 1 is a misreading, never a conflict.
    /// </summary>
    private static bool BirthsMoreThanYearsFrom(PartialDate dob, int age, PartialDate at, int years)
    {
        var (on, born) = (at.LatestDay, dob.LatestDay);
        if (age + 1 >= on.Year) return false;
        var (earliest, latest) = (on.AddYears(-(age + 1)).AddDays(1), on.AddYears(-age));
        return born > latest.AddYears(years) || earliest > born.AddYears(years);
    }

    private static Evidence NotComparable(string note) =>
        new(EvidenceGroup.StatedAge, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, ReasonCodes.AgeNotComparable, note);

    /// <summary>"44 歲" or "43～44 歲": every age the person can have at a possibly imprecise time point.</summary>
    public static string AgeRange(PartialDate dob, PartialDate at)
    {
        var max = dob.MaxAgeAt(at);
        var min = Math.Max(0, dob.MinAgeAt(at));
        return min == max ? $"{max} 歲" : $"{min}～{max} 歲";
    }

    internal static bool IsFullForm(string name) => StatedAges.IsFullForm(name);
}
