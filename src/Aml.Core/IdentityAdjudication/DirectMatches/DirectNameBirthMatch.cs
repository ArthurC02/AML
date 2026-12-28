using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
using Aml.Core.PartiesAndLists.NameStatistics;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.IdentityAdjudication.DirectMatches;

internal static class DirectNameBirthMatch
{
    public const string Reason = "DIRECT_NAME_BIRTH_MATCH";
    public const string CommonName = "COMMON_NAME_NO_DIRECT_MATCH";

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

    private static readonly string[] BirthDateFields = ["出生日期", RealDates.CustomerBirthField, "Date of Birth", RealDates.ProfileBirthField];
    private const string ProfileCitizenshipField = "Citizenship";

    internal static Outcome? Read(CandidatePair pair, IReadOnlyDictionary<EvidenceGroup, Evidence> e, NameFrequencyPolicy names)
    {
        var (s, p) = (pair.Subject, pair.Profile);
        if (s.IsEntity || !FullBirthOnBothSides(pair.Real)) return null;
        var country = Country(s, p, names);
        List<string> agreeing = country is null ? [] : AgreeingNames(s, p, country.Profile);
        if (agreeing.Count == 0 && e[EvidenceGroup.Name].Status != ComparisonStatus.Exact) return null;
        if (country is null || agreeing.Count == 0 || !BirthAgrees(pair.Real) || e[EvidenceGroup.Gender].Status != ComparisonStatus.Exact
            || !DirectDocumentMatch.NothingAgainst(p, e, reasonCodes: [])
            || EvidenceBuilder.IsUnsettled(e.GetValueOrDefault(EvidenceGroup.Document))
            || DirectDocumentMatch.Against(e, HardConflictGate.RecordedReasons(s, p)).Count > 0) return new(Verdict.Declined);

        var source = DirectMatchWords.NameStatistics(country.Profile.Country);
        var judged = agreeing.Select(n => country.Judge(n, s.Gender)).ToList();
        if (judged.Any(x => x is null)) return new(Verdict.Common, source + DirectMatchWords.NameNotSplit);
        var worst = judged.OfType<NamesakeJudgement>().MaxBy(x => x.Estimate.FullTableName is null ? x.Estimate.Namesakes : double.MaxValue)!;
        return new(worst.Common ? Verdict.Common : Verdict.Match, source + worst.Note());
    }

    internal static (NameEstimate Estimate, NameFrequencyCountry Country)? NameEstimateOf(ScreenedSubject s, SourceProfile p, NameFrequencyPolicy names)
    {
        if (s.IsEntity || Country(s, p, names) is not { } country) return null;
        var estimates = AgreeingNames(s, p, country.Profile).Select(n => country.Profile.Estimate(n, s.Gender, country.Settings.DependenceFactor)).ToList();
        return estimates.Count == 0 || estimates.Any(x => x is null) ? null : (estimates.OfType<NameEstimate>().MaxBy(x => x.Namesakes)!, country);
    }

    internal static bool BirthAgrees(RealDates.Pair pair) =>
        pair.Subject.DateOfBirth is { Precision: DatePrecision.Day } dob && !FirstOfJanuary(dob) && pair.Supplied.Customer == dob
        && pair.Supplied.Profile.Distinct().ToList() is [{ Precision: DatePrecision.Day } only] && only == dob
        && pair.Profile.DatesOfBirth.Distinct().ToList() is [var kept] && kept == dob
        && !pair.Subject.Findings.Concat(pair.Profile.Findings).Any(f => BirthDateFields.Contains(FieldOf(f)));

    private static bool FirstOfJanuary(PartialDate? d) => d is { Precision: DatePrecision.Day, Month: 1, Day: 1 };

    internal static bool RestsOnFirstOfJanuary(ScreenedSubject s, Evidence? birth) =>
        birth is { IsSupport: true, Strength: Strength.High } && FirstOfJanuary(s.DateOfBirth);

    private static bool FullBirthOnBothSides(RealDates.Pair pair) =>
        pair.Subject.DateOfBirth is { Precision: DatePrecision.Day } dob && pair.Supplied.Customer == dob && pair.Supplied.Profile.Contains(dob);

    private static string FieldOf(string finding) => finding.IndexOf(':', StringComparison.Ordinal) is var at and >= 0 ? finding[(at + 1)..] : "";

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
