using Aml.Core.NameStatistics;
using Aml.Core.Normalization;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

/// <summary>
/// Direct name and birth match (identity-adjudication.md#direct-name-and-birth-match): a natural person without an agreeing
/// document is MATCH when a name the country's statistics describe agrees as written, the one full birth date the Profile
/// supplies equals the customer's, the genders agree, the customer's one nationality has name statistics and the Profile
/// holds it too, the name is not common there (<see cref="NameFrequency"/>), and nothing that blocks the direct document
/// match stands against the pair. Tried after the gate and the direct document match, before stage 3. Nothing here is a country.
/// </summary>
internal static class DirectNameBirthMatch
{
    public const string Reason = "DIRECT_NAME_BIRTH_MATCH";
    public const string CommonName = "COMMON_NAME_NO_DIRECT_MATCH";

    /// <summary>The birth dates as supplied, before <see cref="RealDates"/> dropped any.</summary>
    internal sealed record SuppliedBirth(PartialDate? Customer, IReadOnlyList<PartialDate> Profile)
    {
        internal static SuppliedBirth Of(ScreenedSubject s, SourceProfile p) => new(s.DateOfBirth, p.DatesOfBirth);
    }

    /// <summary>The rule applied but another of its conditions failed, and the match weight would otherwise have concluded MATCH.</summary>
    public const string NotMet = "DIRECT_NAME_BIRTH_NOT_MET";

    /// <summary>What the rule gives a pair it applies to.</summary>
    internal enum Verdict
    {
        /// <summary>MATCH (<see cref="Reason"/>).</summary>
        Match,
        /// <summary>The name is common (<see cref="CommonName"/>).</summary>
        Common,
        /// <summary>Another of its conditions fails: the birth dates as supplied, the gender, the nationality's statistics, the name's form, or counter-evidence.</summary>
        Declined,
    }

    /// <summary>The verdict, with the numbers used, in words, for the NAME evidence's note (MATCH or a common name only; bare codes).</summary>
    internal sealed record Outcome(Verdict Verdict, string? Note = null)
    {
        internal bool Match => Verdict == Verdict.Match;
    }

    // Every name a reader or RealDates gives a birth-date field in a finding (UNPARSEABLE:出生日期, DATE_AFTER_ANALYSIS_DATE:datesOfBirth …).
    private static readonly string[] BirthDateFields = ["出生日期", RealDates.CustomerBirthField, "Date of Birth", RealDates.ProfileBirthField];
    // The fields a country value is read from: the customer's 國籍 1, 國籍 2 …, the Profile's Citizenship.
    private const string CustomerNationalityField = "國籍";
    private const string ProfileCitizenshipField = "Citizenship";

    /// <summary>
    /// Null when the rule does not apply: an entity, no full birth date the customer supplies that the Profile also supplies,
    /// or no agreeing name (neither the NAME evidence EXACT nor a name the statistics describe agreeing as written).
    /// Otherwise MATCH, a common name, or declined by another of its conditions.
    /// </summary>
    /// <param name="recorded">The pair's <see cref="DirectDocumentMatch.RecordedWhateverSupport"/>, read once.</param>
    internal static Outcome? Read(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence> e,
        IReadOnlyList<string> recorded, NameFrequencyPolicy names, SuppliedBirth supplied)
    {
        if (s.IsEntity || !FullBirthOnBothSides(s, supplied)) return null;
        var country = Country(s, p, names);
        List<string> agreeing = country is null ? [] : AgreeingNames(s, p, country.Profile);
        if (agreeing.Count == 0 && e[EvidenceGroup.Name].Status != ComparisonStatus.Exact) return null;
        if (country is null || agreeing.Count == 0 || !BirthAgrees(s, p, supplied) || e[EvidenceGroup.Gender].Status != ComparisonStatus.Exact
            || !DirectDocumentMatch.NothingAgainst(p, e, hardConflict: null, reasonCodes: [])
            || IdentityDecisionPolicy.IsUnsettled(e.GetValueOrDefault(EvidenceGroup.Document))
            || DirectDocumentMatch.Against(e, recorded).Count > 0) return new(Verdict.Declined);

        // The most common of the agreeing names decides; one that cannot be estimated is common. A name in the full-name table
        // counts as the most common, so this verdict never calls such a name uncommon. NameEstimateOf chooses differently on
        // purpose (the largest estimate, for the weight's u): each is the cautious choice for its use.
        var source = $"依 {country.Profile.Country} 姓名統計，";
        var estimates = agreeing.Select(n => NameFrequency.Estimate(n, s.Gender, country)).ToList();
        if (estimates.Any(x => x is null)) return new(Verdict.Common, source + "姓名無法分出姓與名，無法估計");
        var worst = estimates.OfType<NameEstimate>().MaxBy(x => x.FullTableName is null ? x.Namesakes : double.MaxValue)!;
        return new(worst.Common ? Verdict.Common : Verdict.Match, source + worst.Detail());
    }

    /// <summary>
    /// The estimate the match weight reads, without this rule's birth-date, gender and counter-evidence conditions: the largest
    /// namesake estimate among the agreeing names the customer's one nationality's statistics describe (a name in the full-name
    /// table at its own estimate), with that country, so the exact-name term is never larger than the commonest agreeing name
    /// allows. <see cref="Read"/> chooses differently on purpose (a full-table name counts as the most common, for the
    /// verdict): each is the cautious choice for its use. Null when no statistics apply
    /// (no such nationality, no agreeing name of the counted form, or a name that cannot be estimated). The match weight
    /// reads it as the name's u (<see cref="FellegiSunter.NameFrequencyU"/>).
    /// </summary>
    internal static (NameEstimate Estimate, NameFrequencyCountry Country)? NameEstimateOf(ScreenedSubject s, SourceProfile p, NameFrequencyPolicy names)
    {
        if (s.IsEntity || Country(s, p, names) is not { } country) return null;
        var estimates = AgreeingNames(s, p, country.Profile).Select(n => NameFrequency.Estimate(n, s.Gender, country)).ToList();
        return estimates.Count == 0 || estimates.Any(x => x is null) ? null : (estimates.OfType<NameEstimate>().MaxBy(x => x.Namesakes)!, country);
    }

    /// <summary>This rule decided the pair's MATCH (its code comes first).</summary>
    internal static bool Decided(IReadOnlyList<string> reasonCodes) => reasonCodes.Count > 0 && reasonCodes[0] == Reason;

    /// <summary>
    /// The customer's full birth date, as supplied, equals the Profile's one birth date as supplied, precise to the day; no
    /// date was dropped and no finding names a birth date on either side.
    /// </summary>
    internal static bool BirthAgrees(ScreenedSubject s, SourceProfile p, SuppliedBirth supplied) =>
        s.DateOfBirth is { Precision: DatePrecision.Day } dob && supplied.Customer == dob
        && supplied.Profile.Distinct().ToList() is [{ Precision: DatePrecision.Day } only] && only == dob
        && p.DatesOfBirth.Distinct().ToList() is [var kept] && kept == dob
        && !s.Findings.Concat(p.Findings).Any(f => BirthDateFields.Contains(FieldOf(f)));

    /// <summary>The customer supplies a full birth date that RealDates kept, and the Profile supplies that date among its own.</summary>
    private static bool FullBirthOnBothSides(ScreenedSubject s, SuppliedBirth supplied) =>
        s.DateOfBirth is { Precision: DatePrecision.Day } dob && supplied.Customer == dob && supplied.Profile.Contains(dob);

    private static string FieldOf(string finding) => finding.IndexOf(':', StringComparison.Ordinal) is var at and >= 0 ? finding[(at + 1)..] : "";

    /// <summary>
    /// The statistics of the customer's one nationality, when the Profile holds that country too and every country value on
    /// either side was read as countries (no finding says otherwise, and none maps to no country or only in part).
    /// </summary>
    private static NameFrequencyCountry? Country(ScreenedSubject s, SourceProfile p, NameFrequencyPolicy names) =>
        !Unreadable(s.Findings, CustomerNationalityField) && !Unreadable(p.Findings, ProfileCitizenshipField)
        && s.Nationalities.All(Typed) && p.Citizenship.All(Typed)
        && EvidenceBuilder.ComparedCountries(s.Nationalities) is { Count: 1 } own && names.For(own.Single()) is { } country
        && EvidenceBuilder.ComparedCountries(p.Citizenship).Contains(country.Profile.Country) ? country : null;

    /// <summary>A supplied country value that is a placeholder (-, N/A) or wholly one or more countries: a code, or a name read without a piece left over.</summary>
    private static bool Typed(string value) =>
        SourceValues.NullIfPlaceholder(value) is null || SourceValues.TypedCountries(value).Count > 0 && (Countries.IsAlpha2(value.Trim()) || !SourceValues.CountryValues(value).Ambiguous);

    private static bool Unreadable(IEnumerable<string> findings, string field) =>
        findings.Any(f => f.StartsWith($"{Findings.Ambiguous}:{field}", StringComparison.Ordinal) || f.StartsWith($"{Findings.Unparseable}:{field}", StringComparison.Ordinal));

    /// <summary>Every customer and Profile name the statistics describe in a pair the profile says agree.</summary>
    private static List<string> AgreeingNames(ScreenedSubject s, SourceProfile p, NameFrequencyProfile profile)
    {
        List<string> Qualifying(IEnumerable<string> names) => [.. names.Where(profile.Qualifies)];
        return [.. Qualifying(s.Names).SelectMany(a => Qualifying(p.Names).Where(b => profile.Agree(a, b)), (a, b) => new[] { a, b })
            .SelectMany(x => x).Distinct(StringComparer.Ordinal)];
    }
}
