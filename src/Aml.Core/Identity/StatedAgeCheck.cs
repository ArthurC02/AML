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
    /// <summary>
    /// Every age read next to any of the Profile's names in every item (<see cref="NewsStated.Ages"/>), each at its item's
    /// report date, as one reading whatever their order: a difference when any age is far (it blocks every automatic MATCH),
    /// else compatible when any is, else not comparable. Every distinct note is kept. Whether the pair may close is
    /// <see cref="Concludes"/>.
    /// </summary>
    /// <param name="fullFormsOnly">Read only next to a <see cref="StatedAges.IsFullForm"/> name, a Latin one as a whole word.</param>
    public static Evidence? Check(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, bool fullFormsOnly = false) =>
        Check(s, news, PairTexts.ReadNews(p, news), fullFormsOnly, NewsItem.SourceIds(p.ProfileKey, news));

    /// <summary>As <see cref="Check(ScreenedSubject, SourceProfile, IReadOnlyList{NewsItem}, bool)"/> next to any name form, from each item's stated reading.</summary>
    /// <param name="stated">Each item's stated reading (<see cref="NewsStated"/>), in the order of <paramref name="news"/>.</param>
    /// <param name="findings">Gets <c>UNPARSEABLE:statedAge</c> once for every age that could not be read (<see cref="NewsStated.InvalidAges"/>).</param>
    /// <param name="ids">Each item's source id (<see cref="NewsItem.SourceId"/>), in the order of <paramref name="news"/>: the
    /// evidence's <see cref="Evidence.Sources"/> are the items with an age of the outcome that stands (a far age for a
    /// difference, a compatible one for compatible, else one not comparable). Null: no sources.</param>
    internal static Evidence? Check(ScreenedSubject s, IReadOnlyList<NewsItem> news, IReadOnlyList<NewsStated> stated, List<string>? findings, IReadOnlyList<string>? ids = null)
    {
        // One finding for every age an item states that could not be read; a count of zero or less gives none.
        findings?.AddRange(stated.SelectMany(r => Enumerable.Repeat($"{Findings.Unparseable}:statedAge", Math.Max(0, r.InvalidAges))));
        return Check(s, news, stated, fullFormsOnly: false, ids);
    }

    private static Evidence? Check(ScreenedSubject s, IReadOnlyList<NewsItem> news, IReadOnlyList<NewsStated> stated, bool fullFormsOnly, IReadOnlyList<string>? ids)
    {
        var compared = Compared(s, news, stated, fullFormsOnly).ToList();
        var read = compared.Select(a => a.Evidence).ToList();
        if (read.Count == 0) return null;
        var stands = read.FirstOrDefault(e => e.Status == ComparisonStatus.Conflict) ?? read.FirstOrDefault(e => e.Status == ComparisonStatus.Exact) ?? read[0];
        var notes = read.Select(e => e.Note).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        IReadOnlyList<string>? sources = ids is null ? null
            : [.. compared.Where(a => a.Evidence.Status == stands.Status).Select(a => ids[a.Item]).Distinct(StringComparer.Ordinal)];
        return (notes.Count <= 1 ? stands : stands with { Note = string.Join("；", notes) }) with { Sources = sources };
    }

    public static Evidence? Check(ScreenedSubject s, SourceProfile p, NewsItem? news, bool fullFormsOnly = false) =>
        news is null ? null : Check(s, p, [news], fullFormsOnly);

    /// <summary>Some age read in the items, certain or not, next to any name form, is compatible: the pair stays open.</summary>
    internal static bool HoldsOpen(ScreenedSubject s, IReadOnlyList<NewsItem> news, IReadOnlyList<NewsStated> stated) =>
        Compared(s, news, stated, fullFormsOnly: false).Any(a => a.Evidence.Status == ComparisonStatus.Exact);

    /// <summary>
    /// The stated ages may close the pair (STATED_DOB_CONFLICT, HardConflictGate): a certain age read next to a full name
    /// form is far, and no age read anywhere, certain or not, next to any form, is compatible. An uncertain age (next to a
    /// name that is not a whole mention) blocks and holds open, but never closes; nor do the ages of a Profile with more name
    /// forms than the search covers (<see cref="StatedAges.SearchesEveryName"/>).
    /// </summary>
    internal static bool Concludes(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, IReadOnlyList<NewsStated> stated) =>
        StatedAges.SearchesEveryName(p.Names) && !HoldsOpen(s, news, stated)
        && Compared(s, news, stated, fullFormsOnly: true).Any(a => !a.Uncertain && a.Evidence.Status == ComparisonStatus.Conflict);

    // Every age of each item's reading (next to a full name form with fullFormsOnly), compared at that item's report date, with the item's place.
    private static IEnumerable<(Evidence Evidence, bool Uncertain, int Item)> Compared(ScreenedSubject s, IReadOnlyList<NewsItem> news, IReadOnlyList<NewsStated> stated, bool fullFormsOnly) =>
        news.SelectMany((n, i) => (fullFormsOnly ? stated[i].FullFormAges : stated[i].Ages).Select(a => (Compare(s, n, a.Age, a.StatedAtEventTime), a.Uncertain, i)));

    private static Evidence Compare(ScreenedSubject s, NewsItem news, int stated, bool statedAtEventTime)
    {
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
}
