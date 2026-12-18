using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Ages;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

/// <summary>docs/domain/identity-rules.md#age-stated-in-a-source: compared at the report date by the births the age allows.</summary>
public static class StatedAgeCheck
{
    /// <summary>A difference when any age is far, else compatible when any is; whether the pair may close is <see cref="Concludes"/>.</summary>
    public static Evidence? Check(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, bool fullFormsOnly = false) =>
        Check(s, news, PairTexts.ReadNews(p, news), fullFormsOnly, NewsItem.SourceIds(p.ProfileKey, news));

    internal static Evidence? Check(ScreenedSubject s, IReadOnlyList<NewsItem> news, IReadOnlyList<NewsStated> stated, List<string>? findings, IReadOnlyList<string>? ids = null)
    {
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

    internal static bool HoldsOpen(ScreenedSubject s, IReadOnlyList<NewsItem> news, IReadOnlyList<NewsStated> stated) =>
        Compared(s, news, stated, fullFormsOnly: false).Any(a => a.Evidence.Status == ComparisonStatus.Exact);

    /// <summary>An uncertain age (next to a mention that is not whole, or unread) blocks and holds open, but never closes.</summary>
    internal static bool Concludes(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, IReadOnlyList<NewsStated> stated) =>
        StatedAges.SearchesEveryName(p.Names) && !HoldsOpen(s, news, stated)
        && Compared(s, news, stated, fullFormsOnly: true).Any(a => !a.Uncertain && a.Evidence.Status == ComparisonStatus.Conflict);

    private static IEnumerable<(Evidence Evidence, bool Uncertain, int Item)> Compared(ScreenedSubject s, IReadOnlyList<NewsItem> news, IReadOnlyList<NewsStated> stated, bool fullFormsOnly) =>
        news.SelectMany((n, i) => (fullFormsOnly ? stated[i].FullFormAges : stated[i].Ages).Select(a => (Compare(s, n, a), a.Uncertain, i)));

    private static Evidence Compare(ScreenedSubject s, NewsItem news, StatedAge age)
    {
        var stated = age.Upper is { } upper && upper > age.Age ? $"{age.Age}–{upper}" : $"{age.Age}";
        if (age.StatedAtEventTime)
            return NotComparable($"報導年齡 {stated} 歲（事件當時）；事件日期未知，不與報導日期比較");
        if (s.DateOfBirth is not { Precision: DatePrecision.Day } dob || news.PublishedOn is not { Precision: DatePrecision.Day } at)
            return NotComparable(s.DateOfBirth is { } partial && news.PublishedOn is { } on && partial.MaxAgeAt(on) >= 0
                ? $"報導年齡 {stated} 歲；缺少完整出生日期或報導日期，依報導日期 {on} 可能為 {AgeRange(partial, on)}，不比較"
                : $"報導年齡 {stated} 歲；缺少完整出生日期或報導日期，無法換算");

        var exactAge = dob.MaxAgeAt(at);
        var note = $"報導年齡 {stated} 歲；依報導日期 {at} 推算 {exactAge} 歲";
        // The two-year rule of a birth date, on the births the age allows. Away from 29 February that is a ±2 age difference;
        // at it the two differ by a day.
        return !BirthsMoreThanYearsFrom(dob, age.Age, age.Upper ?? age.Age, at, EvidenceBuilder.DobToleranceYears)
            ? new Evidence(EvidenceGroup.StatedAge, Direction.Neutral, ComparisonStatus.Exact, Strength.None, ReasonCodes.AgeCompatibleAtReport, note)
            : new Evidence(EvidenceGroup.StatedAge, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.AgeDifferenceAtReport, note);
    }

    // An age reaching before year 1 is a misreading, never a conflict. An uncertain span allows the births of all its ages.
    private static bool BirthsMoreThanYearsFrom(PartialDate dob, int low, int high, PartialDate at, int years)
    {
        var (on, born) = (at.LatestDay, dob.LatestDay);
        if (high + 1 >= on.Year) return false;
        var (earliest, latest) = (on.AddYears(-(high + 1)).AddDays(1), on.AddYears(-low));
        return born > latest.AddYears(years) || earliest > born.AddYears(years);
    }

    private static Evidence NotComparable(string note) =>
        new(EvidenceGroup.StatedAge, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, ReasonCodes.AgeNotComparable, note);

    public static string AgeRange(PartialDate dob, PartialDate at)
    {
        var max = dob.MaxAgeAt(at);
        var min = Math.Max(0, dob.MinAgeAt(at));
        return min == max ? $"{max} 歲" : $"{min}～{max} 歲";
    }
}
