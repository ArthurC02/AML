using Aml.Core.Normalization;
using Aml.Core.PublicText;
using Aml.Core.Retrieval;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

/// <summary>
/// The birth date and the gender attached news writes right next to the Profile person's name
/// (identity-adjudication.md, birth date and gender stated in a source), set against the customer's. The news is not an
/// approved field and its value is the person's only because it stands next to the name, so an agreeing birth date is
/// weaker support than the Profile's own, and a difference keeps the pair in REVIEW, unless every stated value is more than
/// two years off and the Profile has no DOB of its own (<see cref="HardConflictGate"/>, STATED_DOB_CONFLICT).
/// </summary>
public static class NewsStatedCheck
{
    public static Evidence? CheckBirthDate(ScreenedSubject s, SourceProfile p, NewsItem? news, Evidence? profileDateOfBirth) =>
        CheckBirthDate(s, p, Items(news), profileDateOfBirth);

    private static IReadOnlyList<NewsItem> Items(NewsItem? news) => news is null ? [] : [news];

    /// <summary>The birth dates every news item of the Profile states next to the name, taken together as one item's are.</summary>
    public static Evidence? CheckBirthDate(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, Evidence? profileDateOfBirth) =>
        CheckBirthDate(s, p, PairTexts.Of(PairTexts.ReadNews(p, news)).Stated, profileDateOfBirth, NewsItem.SourceIds(p.ProfileKey, news));

    /// <summary>
    /// What each news item states next to the Profile person's names (any form, not as whole words; <see cref="NewsStated.Identifiers"/>),
    /// without a birth date that cannot be read or lies after <paramref name="asOf"/>, each left out with its finding.
    /// </summary>
    internal static IReadOnlyList<IReadOnlyList<NewsIdentifier>> Stated(IReadOnlyList<NewsStated> read, DateOnly? asOf = null, List<string>? findings = null) =>
        [.. read.Select(r => (IReadOnlyList<NewsIdentifier>)[.. r.Identifiers.Where(i =>
            i.Kind != NewsIdentifierKind.BirthDate || KeepBirthDate(i.Text, asOf, findings))])];

    private static bool KeepBirthDate(string? text, DateOnly? asOf, List<string>? findings)
    {
        var date = text is null ? null : NewsBirthDates.Parse(text);
        if (date is { } d && d.IsRealDate(asOf)) return true;
        var code = date is null ? Findings.Unparseable : Findings.DateAfterAnalysisDate;
        findings?.Add($"{code}:statedBirthDate");
        return false;
    }

    /// <param name="read">What each item states (<see cref="Stated"/>).</param>
    /// <param name="ids">Each item's source id (<see cref="NewsItem.SourceId"/>), in the order of <paramref name="read"/>: the
    /// evidence's <see cref="Evidence.Sources"/> are the items stating the value its outcome rests on (an agreeing date for an
    /// agreement, a differing one for a difference, any date otherwise). Null: no sources.</param>
    internal static Evidence? CheckBirthDate(ScreenedSubject s, SourceProfile p, IReadOnlyList<IReadOnlyList<NewsIdentifier>> read, Evidence? profileDateOfBirth,
        IReadOnlyList<string>? ids = null)
    {
        const EvidenceGroup g = EvidenceGroup.StatedBirthDate;
        var stated = StatedBirthDates(read);
        if (stated.Count == 0) return null;
        var written = string.Join("、", stated);
        // The items one of whose dates passes the test, by their source ids.
        IReadOnlyList<string>? From(Func<PartialDate, bool> test) => ids is null ? null
            : [.. ids.Where((_, i) => Values([read[i]], NewsIdentifierKind.BirthDate).Select(NewsBirthDates.Parse).OfType<PartialDate>().Any(test)).Distinct(StringComparer.Ordinal)];
        if (s.DateOfBirth is not { } dob)
            return new(g, Direction.Neutral, ComparisonStatus.SubjectMissing, Strength.None, null, $"新聞所載出生日期 {written}", From(_ => true));

        var note = $"新聞所載出生日期 {written}；客戶出生日期 {dob}";
        // The Profile's own birth date and the news tell the same fact: when the Profile's agrees, the news adds no second
        // support, and its difference is a disagreement between two sources, not with the customer.
        var profileAgrees = profileDateOfBirth?.IsSupport == true;
        // A received page's date within two years of the customer's is neutral: neither agreement nor a difference (user,
        // 2026-11-27); attached news keeps its difference. Every date further off is the difference HardConflictGate closes
        // as STATED_DOB_CONFLICT.
        if (EvidenceBuilder.AgreedPrecision(dob, stated) is not { } precision)
        {
            var differing = From(d => !dob.AgreesWith(d));
            return profileAgrees
                ? new(g, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, ReasonCodes.NewsBirthDateDifference, note, differing)
                : ProfileKeys.IsWeb(p.ProfileKey) && stated.Exists(d => !dob.IsMoreThanYearsApart(d, EvidenceBuilder.DobToleranceYears))
                ? new(g, Direction.Neutral, ComparisonStatus.Partial, Strength.None, ReasonCodes.PageBirthDateWithinTolerance, note, differing)
                : new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.NewsBirthDateDifference, note, differing);
        }
        var status = precision == DatePrecision.Day ? ComparisonStatus.Exact : ComparisonStatus.Partial;
        // Scattered dates next to one name are several people written the same way (masked names): agreeing with one of
        // them is not support, as with a Profile's scattered birth dates.
        if (EvidenceBuilder.AreScattered(stated))
            return new(g, Direction.Neutral, status, Strength.None, ReasonCodes.NewsBirthDateAmbiguous, note, From(_ => true));
        var agreeing = From(dob.AgreesWith);
        return profileAgrees
            ? new(g, Direction.Neutral, status, Strength.None, ReasonCodes.NewsBirthDateAgrees, note, agreeing)
            : new(g, Direction.Support, status, precision == DatePrecision.Day ? Strength.Medium : Strength.Low, ReasonCodes.NewsBirthDateAgrees, note, agreeing);
    }

    /// <summary>
    /// The distinct birth dates written next to the Profile person's names (<see cref="Stated"/>), without a coarser one a
    /// more precise one covers.
    /// </summary>
    internal static List<PartialDate> StatedBirthDates(IReadOnlyList<IReadOnlyList<NewsIdentifier>> read) =>
        MostPrecise(Values(read, NewsIdentifierKind.BirthDate));

    /// <summary>
    /// As <see cref="StatedBirthDates"/>, next to a full name form only (<see cref="StatedAges.IsFullForm"/>) that is a whole
    /// mention (<see cref="StatedAges.IsWholeMention"/>; <see cref="NewsStated.FullFormBirthDates"/>): the dates that may
    /// conclude. A date next to a mention that is not whole is uncertain: read among all forms it still blocks or holds open,
    /// it never concludes.
    /// </summary>
    internal static List<PartialDate> FullFormBirthDates(IReadOnlyList<NewsStated> read, DateOnly? asOf) =>
        MostPrecise(read.SelectMany(r => r.FullFormBirthDates), asOf);

    private static List<PartialDate> MostPrecise(IEnumerable<string> texts, DateOnly? asOf = null) =>
        EvidenceBuilder.WithoutCovered(texts.Select(NewsBirthDates.Parse).OfType<PartialDate>().Where(d => d.IsRealDate(asOf)));

    public static Evidence? CheckGender(ScreenedSubject s, SourceProfile p, NewsItem? news) => CheckGender(s, p, Items(news));

    /// <summary>The genders every news item of the Profile states next to the name, taken together: one gender or no reading.</summary>
    public static Evidence? CheckGender(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news) =>
        CheckGender(s, p, PairTexts.Of(PairTexts.ReadNews(p, news)).Stated, NewsItem.SourceIds(p.ProfileKey, news));

    /// <param name="read">What each item states (<see cref="Stated"/>).</param>
    /// <param name="ids">Each item's source id, in the order of <paramref name="read"/>: the evidence's
    /// <see cref="Evidence.Sources"/> are the items stating the one gender read. Null: no sources.</param>
    internal static Evidence? CheckGender(ScreenedSubject s, SourceProfile p, IReadOnlyList<IReadOnlyList<NewsIdentifier>> read, IReadOnlyList<string>? ids = null)
    {
        const EvidenceGroup g = EvidenceGroup.StatedGender;
        if (SourceValues.ComparedGender(s.Gender) is not { } gender) return null;
        var stated = Genders(read).Distinct().ToList();
        if (stated.Count != 1) return null; // none, or both next to one written name: no reading
        var note = $"新聞所載性別 {stated[0]}";
        // Every item that states a gender states this one.
        IReadOnlyList<string>? sources = ids is null ? null : [.. ids.Where((_, i) => Genders([read[i]]).Any()).Distinct(StringComparer.Ordinal)];
        if ((stated[0] == '男' ? Gender.Male : Gender.Female) == gender)
            return new(g, Direction.Neutral, ComparisonStatus.Exact, Strength.None, ReasonCodes.NewsGenderAgrees, note, sources);
        return p.Gender == gender // the Profile's own gender agrees: two sources disagree, not the customer
            ? new(g, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, ReasonCodes.NewsGenderDifference, note, sources)
            : new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.NewsGenderDifference, note, sources);
    }

    private static IEnumerable<char> Genders(IEnumerable<IReadOnlyList<NewsIdentifier>> read) =>
        Values(read, NewsIdentifierKind.Gender).Select(t => t[0]).Where(c => c is '男' or '女');

    private static IEnumerable<string> Values(IEnumerable<IReadOnlyList<NewsIdentifier>> read, NewsIdentifierKind kind) =>
        read.SelectMany(r => r).Where(i => i.Kind == kind && !string.IsNullOrEmpty(i.Text)).Select(i => i.Text!);

    /// <inheritdoc cref="NewsBirthDates.Parse"/>
    public static PartialDate? Parse(string text) => NewsBirthDates.Parse(text);
}
