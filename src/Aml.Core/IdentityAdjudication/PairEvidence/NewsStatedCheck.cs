using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

/// <summary>docs/domain/identity-rules.md#values-stated-in-a-source.</summary>
public static class NewsStatedCheck
{
    public static Evidence? CheckBirthDate(ScreenedSubject s, SourceProfile p, NewsItem? news, Evidence? profileDateOfBirth) =>
        CheckBirthDate(s, p, Items(news), profileDateOfBirth);

    private static IReadOnlyList<NewsItem> Items(NewsItem? news) => news is null ? [] : [news];

    public static Evidence? CheckBirthDate(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, Evidence? profileDateOfBirth) =>
        CheckBirthDate(s, p, PairTexts.Of(PairTexts.ReadNews(p, news)).Stated, profileDateOfBirth, NewsItem.SourceIds(p.ProfileKey, news));

    /// <summary>A birth date that cannot be read or lies after <paramref name="asOf"/> is left out with its finding.</summary>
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

    /// <param name="ids">In the order of <paramref name="read"/>; the Sources are the items stating the value the outcome rests on.</param>
    internal static Evidence? CheckBirthDate(ScreenedSubject s, SourceProfile p, IReadOnlyList<IReadOnlyList<NewsIdentifier>> read, Evidence? profileDateOfBirth,
        IReadOnlyList<string>? ids = null)
    {
        const EvidenceGroup g = EvidenceGroup.StatedBirthDate;
        var stated = StatedBirthDates(read);
        if (stated.Count == 0) return null;
        var written = EvidenceNoteWords.Dates(stated);
        IReadOnlyList<string>? From(Func<PartialDate, bool> test) => ids is null ? null
            : [.. ids.Where((_, i) => Values([read[i]], NewsIdentifierKind.BirthDate).Select(NewsBirthDates.Parse).OfType<PartialDate>().Any(test)).Distinct(StringComparer.Ordinal)];
        if (s.DateOfBirth is not { } dob)
            return new(g, Direction.Neutral, ComparisonStatus.SubjectMissing, Strength.None, null, EvidenceNoteWords.NewsBirthDates(written), From(_ => true));

        var note = EvidenceNoteWords.NewsBirthDatesBeside(written, dob);
        // When the Profile's own date agrees, the news adds no second support, and its difference is between two sources.
        var profileAgrees = profileDateOfBirth?.IsSupport == true;
        // A web page's date within two years is neutral (user, 2026-11-27), a judgment's alike (briefing, 2026-12-25); attached news keeps its difference.
        if (EvidenceBuilder.AgreedPrecision(dob, stated) is not { } precision)
        {
            var differing = From(d => !dob.AgreesWith(d));
            return profileAgrees
                ? new(g, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, ReasonCodes.NewsBirthDateDifference, note, differing)
                : p.ProfileKey.IsOfDocument && stated.Exists(d => !dob.IsMoreThanYearsApart(d, EvidenceBuilder.DobToleranceYears))
                ? new(g, Direction.Neutral, ComparisonStatus.Partial, Strength.None, ReasonCodes.PageBirthDateWithinTolerance, note, differing)
                : new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.NewsBirthDateDifference, note, differing);
        }
        var status = precision == DatePrecision.Day ? ComparisonStatus.Exact : ComparisonStatus.Partial;
        // Scattered dates next to one name are several people written the same way (masked names): no support.
        if (EvidenceBuilder.AreScattered(stated))
            return new(g, Direction.Neutral, status, Strength.None, ReasonCodes.NewsBirthDateAmbiguous, note, From(_ => true));
        var agreeing = From(dob.AgreesWith);
        return profileAgrees
            ? new(g, Direction.Neutral, status, Strength.None, ReasonCodes.NewsBirthDateAgrees, note, agreeing)
            : new(g, Direction.Support, status, precision == DatePrecision.Day ? Strength.Medium : Strength.Low, ReasonCodes.NewsBirthDateAgrees, note, agreeing);
    }

    internal static List<PartialDate> StatedBirthDates(IReadOnlyList<IReadOnlyList<NewsIdentifier>> read) =>
        MostPrecise(Values(read, NewsIdentifierKind.BirthDate));

    /// <summary>The dates that may conclude: next to a whole mention of a full name form only.</summary>
    internal static List<PartialDate> FullFormBirthDates(IReadOnlyList<NewsStated> read, DateOnly? asOf) =>
        MostPrecise(read.SelectMany(r => r.FullFormBirthDates), asOf);

    private static List<PartialDate> MostPrecise(IEnumerable<string> texts, DateOnly? asOf = null) =>
        EvidenceBuilder.WithoutCovered(texts.Select(NewsBirthDates.Parse).OfType<PartialDate>().Where(d => d.IsRealDate(asOf)));

    public static Evidence? CheckGender(ScreenedSubject s, SourceProfile p, NewsItem? news) => CheckGender(s, p, Items(news));

    public static Evidence? CheckGender(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news) =>
        CheckGender(s, p, PairTexts.Of(PairTexts.ReadNews(p, news)).Stated, NewsItem.SourceIds(p.ProfileKey, news));

    internal static Evidence? CheckGender(ScreenedSubject s, SourceProfile p, IReadOnlyList<IReadOnlyList<NewsIdentifier>> read, IReadOnlyList<string>? ids = null)
    {
        const EvidenceGroup g = EvidenceGroup.StatedGender;
        if (SourceValues.ComparedGender(s.Gender) is not { } gender) return null;
        var stated = Genders(read).Distinct().ToList();
        if (stated.Count != 1) return null; // none, or both next to one written name: no reading
        var note = EvidenceNoteWords.NewsGender(stated[0]);
        IReadOnlyList<string>? sources = ids is null ? null : [.. ids.Where((_, i) => Genders([read[i]]).Any()).Distinct(StringComparer.Ordinal)];
        if ((stated[0] == IdentifierWords.Male ? Gender.Male : Gender.Female) == gender)
            return new(g, Direction.Neutral, ComparisonStatus.Exact, Strength.None, ReasonCodes.NewsGenderAgrees, note, sources);
        return p.Gender == gender // the Profile's own gender agrees: two sources disagree, not the customer
            ? new(g, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, ReasonCodes.NewsGenderDifference, note, sources)
            : new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.NewsGenderDifference, note, sources);
    }

    private static IEnumerable<char> Genders(IEnumerable<IReadOnlyList<NewsIdentifier>> read) =>
        Values(read, NewsIdentifierKind.Gender).Select(t => t[0]).Where(c => c is IdentifierWords.Male or IdentifierWords.Female);

    private static IEnumerable<string> Values(IEnumerable<IReadOnlyList<NewsIdentifier>> read, NewsIdentifierKind kind) =>
        read.SelectMany(r => r).Where(i => i.Kind == kind && !string.IsNullOrEmpty(i.Text)).Select(i => i.Text!);
}
