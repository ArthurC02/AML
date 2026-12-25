using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
using Aml.Core.PartiesAndLists.NameStatistics;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.IdentityAdjudication.DirectMatches;

/// <summary>docs/domain/identity-rules.md#direct-name-and-birth-match. Nothing here is a country: the statistics are parameters.</summary>
internal static class DirectNameBirthMatch
{
    public const string Reason = "DIRECT_NAME_BIRTH_MATCH";
    public const string CommonName = "COMMON_NAME_NO_DIRECT_MATCH";

    /// <summary>The rule applied but another of its conditions failed, and the match weight would otherwise have concluded MATCH.</summary>
    public const string NotMet = "DIRECT_NAME_BIRTH_NOT_MET";

    internal enum Verdict
    {
        Match,
        Common,
        Declined,
    }

    internal sealed record Outcome(Verdict Verdict, string? Note = null)
    {
        internal bool Match => Verdict == Verdict.Match;
    }

    // Every name a reader or RealDates gives a birth-date field in a finding.
    private static readonly string[] BirthDateFields = ["出生日期", RealDates.CustomerBirthField, "Date of Birth", RealDates.ProfileBirthField];
    private const string ProfileCitizenshipField = "Citizenship";

    /// <summary>Null when the rule does not apply: an entity, no full birth date on both sides, or no agreeing name.</summary>
    internal static Outcome? Read(CandidatePair pair, IReadOnlyDictionary<EvidenceGroup, Evidence> e, IReadOnlyList<string> recorded, NameFrequencyPolicy names)
    {
        var (s, p) = (pair.Subject, pair.Profile);
        if (s.IsEntity || !FullBirthOnBothSides(pair)) return null;
        var country = Country(s, p, names);
        List<string> agreeing = country is null ? [] : AgreeingNames(s, p, country.Profile);
        if (agreeing.Count == 0 && e[EvidenceGroup.Name].Status != ComparisonStatus.Exact) return null;
        if (country is null || agreeing.Count == 0 || !BirthAgrees(s, p, pair.Supplied) || e[EvidenceGroup.Gender].Status != ComparisonStatus.Exact
            || !DirectDocumentMatch.NothingAgainst(p, e, hardConflict: null, reasonCodes: [])
            || EvidenceBuilder.IsUnsettled(e.GetValueOrDefault(EvidenceGroup.Document))
            || DirectDocumentMatch.Against(e, recorded).Count > 0) return new(Verdict.Declined);

        // A full-name-table name counts as the most common, so the verdict never calls it uncommon. NameEstimateOf
        // takes the largest estimate instead, for the weight's u: each is the cautious choice for its use.
        var source = DirectMatchWords.NameStatistics(country.Profile.Country);
        var judged = agreeing.Select(n => country.Judge(n, s.Gender)).ToList();
        if (judged.Any(x => x is null)) return new(Verdict.Common, source + DirectMatchWords.NameNotSplit);
        var worst = judged.OfType<NamesakeJudgement>().MaxBy(x => x.Estimate.FullTableName is null ? x.Estimate.Namesakes : double.MaxValue)!;
        return new(worst.Common ? Verdict.Common : Verdict.Match, source + worst.Note());
    }

    /// <summary>For the weight's u: without this rule's other conditions, so the term never exceeds what the commonest agreeing name allows.</summary>
    internal static (NameEstimate Estimate, NameFrequencyCountry Country)? NameEstimateOf(ScreenedSubject s, SourceProfile p, NameFrequencyPolicy names)
    {
        if (s.IsEntity || Country(s, p, names) is not { } country) return null;
        var estimates = AgreeingNames(s, p, country.Profile).Select(n => NameFrequency.Estimate(n, s.Gender, country.Profile, country.Settings.DependenceFactor)).ToList();
        return estimates.Count == 0 || estimates.Any(x => x is null) ? null : (estimates.OfType<NameEstimate>().MaxBy(x => x.Namesakes)!, country);
    }

    /// <summary>Checks the dates as supplied too, so a date RealDates dropped cannot leave one agreeing date behind.</summary>
    internal static bool BirthAgrees(ScreenedSubject s, SourceProfile p, SuppliedBirth supplied) =>
        s.DateOfBirth is { Precision: DatePrecision.Day } dob && !FirstOfJanuary(dob) && supplied.Customer == dob
        && supplied.Profile.Distinct().ToList() is [{ Precision: DatePrecision.Day } only] && only == dob
        && p.DatesOfBirth.Distinct().ToList() is [var kept] && kept == dob
        && !s.Findings.Concat(p.Findings).Any(f => BirthDateFields.Contains(FieldOf(f)));

    /// <summary>The likely placeholder of a year-only value (docs/domain/identity-rules.md#direct-name-and-birth-match).</summary>
    private static bool FirstOfJanuary(PartialDate? d) => d is { Precision: DatePrecision.Day, Month: 1, Day: 1 };

    /// <summary>The birth evidence is a full date on 1 January: it closes the weight's MATCH also where this rule does not apply.</summary>
    internal static bool RestsOnFirstOfJanuary(ScreenedSubject s, Evidence? birth) =>
        birth is { IsSupport: true, Strength: Strength.High } && FirstOfJanuary(s.DateOfBirth);

    private static bool FullBirthOnBothSides(CandidatePair pair) =>
        pair.Subject.DateOfBirth is { Precision: DatePrecision.Day } dob && pair.Supplied.Customer == dob && pair.Supplied.Profile.Contains(dob);

    private static string FieldOf(string finding) => finding.IndexOf(':', StringComparison.Ordinal) is var at and >= 0 ? finding[(at + 1)..] : "";

    /// <summary>Only when every country value on either side was read wholly as countries.</summary>
    private static NameFrequencyCountry? Country(ScreenedSubject s, SourceProfile p, NameFrequencyPolicy names) =>
        !Unreadable(s.Findings, FieldLabels.Nationality) && !Unreadable(p.Findings, ProfileCitizenshipField)
        && s.Nationalities.All(EvidenceBuilder.ReadAsCountries) && p.Citizenship.All(EvidenceBuilder.ReadAsCountries)
        && EvidenceBuilder.ComparedCountries(s.Nationalities) is { Count: 1 } own && names.For(own.Single()) is { } country
        && EvidenceBuilder.ComparedCountries(p.Citizenship).Contains(country.Profile.Country) ? country : null;

    private static bool Unreadable(IEnumerable<string> findings, string field) =>
        findings.Any(f => f.StartsWith($"{Findings.Ambiguous}:{field}", StringComparison.Ordinal) || f.StartsWith($"{Findings.Unparseable}:{field}", StringComparison.Ordinal));

    private static List<string> AgreeingNames(ScreenedSubject s, SourceProfile p, NameFrequencyProfile profile)
    {
        List<string> Qualifying(IEnumerable<string> names) => [.. names.Where(profile.Qualifies)];
        return [.. Qualifying(s.Names).SelectMany(a => Qualifying(p.Names).Where(b => profile.Agree(a, b)), (a, b) => new[] { a, b })
            .SelectMany(x => x).Distinct(StringComparer.Ordinal)];
    }
}
