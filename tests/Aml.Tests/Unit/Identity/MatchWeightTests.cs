using Aml.Core.Cases;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Infra.Txt;

namespace Aml.Tests.Unit.Identity;

/// <summary>
/// The Fellegi-Sunter match weight (identity-adjudication.md#calibration-weight): one level a compared evidence group, the
/// sum of the terms' log2(m/u) (an agreement's never below 0) under a replaceable parameter set, and the guarded FS_WEIGHT_NO_MATCH at stage 3. Expected values are
/// computed by hand from <see cref="Set"/>, whose ratios are powers of two. Invented person: 張文華 / Chang Wen-hua, born
/// 1980-05-20, TW; the Profile person Chang Wen-ming, JP.
/// </summary>
public class MatchWeightTests
{
    // log2(m/u): NAME:EXACT 6, NAME:PARTIAL_NEAR −1, NAME:PARTIAL_FAR −3, NATIONALITY:EXACT 2, NATIONALITY:DIFFERENT −6,
    // DATE_OF_BIRTH:YEAR 3, DATE_OF_BIRTH:DAY 6, DOCUMENT:AGREES 6. Every other level is unweighted (0). NO_MATCH at or
    // below −6; MATCH at 10 or more. NAME:EXACT's u comes from the name statistics only for a Han name of a TW customer.
    private static readonly FellegiSunterParameters Set = new FellegiSunterParameters
    {
        Version = "fs-test-1",
        NoMatchAtOrBelow = -6,
        MatchAtOrAbove = 10,
        Levels = new Dictionary<string, FellegiSunterLevel>
        {
            ["NAME:EXACT"] = new(0.8, 0.0125),
            ["NAME:PARTIAL_NEAR"] = new(0.2, 0.4),
            ["NAME:PARTIAL_FAR"] = new(0.1, 0.8),
            ["NATIONALITY:EXACT"] = new(0.8, 0.2),
            ["NATIONALITY:DIFFERENT"] = new(0.0125, 0.8),
            ["DATE_OF_BIRTH:YEAR"] = new(0.8, 0.1),
            ["DATE_OF_BIRTH:DAY"] = new(0.8, 0.0125),
            ["DOCUMENT:AGREES"] = new(0.8, 0.0125),
        },
    }.Validated();

    private static readonly DateOnly AsOf = new(2026, 12, 3);
    private static readonly PartialDate Born = new(1980, 5, 20);

    private static ScreenedSubject Customer(Gender? gender = null) =>
        new(SubjectRole.Customer, null, ["Chang Wen-hua"], gender, Born, ["TW"], null, null, null, null, [], []);

    private static SourceProfile ListPerson(string name = "Chang Wen-ming", string country = "JP", params PartialDate[] dobs) =>
        new("DJ:1", null, [name], dobs, [country], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    // Levels: evidence in, key out; a row with no key gives no term.

    [Theory]
    [InlineData(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Exact, Strength.None, null, null, "NAME:EXACT")]
    [InlineData(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Partial, Strength.None, Findings.RomanizationVariant, null, "NAME:PARTIAL_READING")]
    [InlineData(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Partial, Strength.None, "NOT_IDENTICAL_AFTER_NORMALIZATION（Jaro-Winkler 0.97，Levenshtein 1，SIMILAR）", 1, "NAME:PARTIAL_NEAR")]
    [InlineData(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Partial, Strength.None, "NOT_IDENTICAL_AFTER_NORMALIZATION（Jaro-Winkler 0.90，Levenshtein 2，SIMILAR）", 2, "NAME:PARTIAL_FAR")]
    [InlineData(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Exact, Strength.None, ReasonCodes.NativeNameConflict, null, "NAME:NATIVE_CONFLICT")]
    [InlineData(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Partial, Strength.None, "ROMANIZATION_VARIANT；NATIVE_NAME_CONFLICT", null, "NAME:NATIVE_CONFLICT")]
    [InlineData(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Partial, Strength.None, NameComparison.NotComparableCrossScript, null, null)]
    [InlineData(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.SubjectMissing, Strength.None, null, null, null)]
    [InlineData(EvidenceGroup.Gender, Direction.Prerequisite, ComparisonStatus.Exact, Strength.None, null, null, "GENDER:EXACT")]
    [InlineData(EvidenceGroup.Gender, Direction.Prerequisite, ComparisonStatus.Conflict, Strength.None, ReasonCodes.GenderConflict, null, "GENDER:DIFFERENT")]
    [InlineData(EvidenceGroup.Gender, Direction.Prerequisite, ComparisonStatus.ProfileMissing, Strength.None, null, null, null)]
    [InlineData(EvidenceGroup.Nationality, Direction.Prerequisite, ComparisonStatus.Exact, Strength.None, null, null, "NATIONALITY:EXACT")]
    [InlineData(EvidenceGroup.Nationality, Direction.Prerequisite, ComparisonStatus.Conflict, Strength.None, null, null, "NATIONALITY:DIFFERENT")]
    [InlineData(EvidenceGroup.Nationality, Direction.Prerequisite, ComparisonStatus.SubjectMissing, Strength.None, null, null, null)]
    [InlineData(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Exact, Strength.High, null, null, "DATE_OF_BIRTH:DAY")]
    [InlineData(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Partial, Strength.Medium, null, null, "DATE_OF_BIRTH:MONTH")]
    [InlineData(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Partial, Strength.Low, ReasonCodes.BirthYearMatchFullDateNotComparable, null, "DATE_OF_BIRTH:YEAR")]
    [InlineData(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Partial, Strength.Low, ReasonCodes.DobAgreesWithinTolerance, null, "DATE_OF_BIRTH:WITHIN_TOLERANCE")]
    [InlineData(EvidenceGroup.DateOfBirth, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, ReasonCodes.DobCalendarYearPattern, null, null)]
    [InlineData(EvidenceGroup.DateOfBirth, Direction.Neutral, ComparisonStatus.Partial, Strength.None, Findings.ProfileMultipleDob, null, null)]
    [InlineData(EvidenceGroup.DateOfBirth, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.FullDobConflict, null, null)]
    [InlineData(EvidenceGroup.Document, Direction.Support, ComparisonStatus.Exact, Strength.Unique, null, null, "DOCUMENT:AGREES")]
    [InlineData(EvidenceGroup.Document, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.DocumentIdentityConflict, null, "DOCUMENT:DIFFERENT")]
    [InlineData(EvidenceGroup.Document, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, null, null, null)]
    [InlineData(EvidenceGroup.StatedGender, Direction.Neutral, ComparisonStatus.Exact, Strength.None, ReasonCodes.NewsGenderAgrees, null, "STATED_GENDER:AGREES")]
    [InlineData(EvidenceGroup.StatedGender, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.NewsGenderDifference, null, "STATED_GENDER:DIFFERENT")]
    [InlineData(EvidenceGroup.StatedGender, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, ReasonCodes.NewsGenderDifference, null, null)]
    [InlineData(EvidenceGroup.StatedAge, Direction.Neutral, ComparisonStatus.Exact, Strength.None, ReasonCodes.AgeCompatibleAtReport, null, "STATED_AGE:AGREES")]
    [InlineData(EvidenceGroup.StatedAge, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.AgeDifferenceAtReport, null, "STATED_AGE:DIFFERENT")]
    [InlineData(EvidenceGroup.StatedBirthDate, Direction.Support, ComparisonStatus.Exact, Strength.Medium, ReasonCodes.NewsBirthDateAgrees, null, "STATED_BIRTH_DATE:AGREES")]
    [InlineData(EvidenceGroup.StatedBirthDate, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.NewsBirthDateDifference, null, "STATED_BIRTH_DATE:DIFFERENT")]
    [InlineData(EvidenceGroup.StatedBirthDate, Direction.Neutral, ComparisonStatus.Exact, Strength.None, ReasonCodes.NewsBirthDateAgrees, null, null)]
    [InlineData(EvidenceGroup.TemporalRole, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.AgeImplausibleAtDocument, null, "TEMPORAL_ROLE:AGE_IMPLAUSIBLE")]
    [InlineData(EvidenceGroup.TemporalRole, Direction.Neutral, ComparisonStatus.Exact, Strength.None, ReasonCodes.TemporallyPlausible, null, null)]
    [InlineData(EvidenceGroup.Address, Direction.Support, ComparisonStatus.Exact, Strength.Low, null, null, "ADDRESS:SUPPORT_LOW")]
    [InlineData(EvidenceGroup.Address, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, null, null, null)]
    [InlineData(EvidenceGroup.Employment, Direction.Support, ComparisonStatus.Exact, Strength.Medium, EvidenceDetails.SameOrganizationSamePeriod, null, "EMPLOYMENT:SUPPORT_MEDIUM")]
    [InlineData(EvidenceGroup.Relationship, Direction.Support, ComparisonStatus.Exact, Strength.Medium, null, null, "RELATIONSHIP:SUPPORT_MEDIUM")]
    [InlineData(EvidenceGroup.CompanyAssociation, Direction.Support, ComparisonStatus.Exact, Strength.Low, null, null, "COMPANY_ASSOCIATION:SUPPORT_LOW")]
    [InlineData(EvidenceGroup.OtherIdentifier, Direction.Support, ComparisonStatus.Exact, Strength.High, null, null, "OTHER_IDENTIFIER:SUPPORT_HIGH")]
    [InlineData(EvidenceGroup.EntityIdentifier, Direction.Support, ComparisonStatus.Exact, Strength.Unique, null, null, "ENTITY_IDENTIFIER:SUPPORT_UNIQUE")]
    public void Each_compared_group_gives_one_level(EvidenceGroup group, Direction direction, ComparisonStatus status, Strength strength, string? detail,
        int? nameDistance, string? level)
    {
        var e = new Evidence(group, direction, status, strength, detail);
        Assert.Equal(level, FellegiSunter.LevelOf(e, () => nameDistance));
        if (level is not null) Assert.Contains(level, FellegiSunter.AllLevels);
    }

    // The near distance is the set's (NearNameEditDistance, default 1).
    [Theory]
    [InlineData("Chang Wen-huai", 1, "NAME:PARTIAL_NEAR")] // one letter added
    [InlineData("Chang Wen-ming", 1, "NAME:PARTIAL_FAR")]  // HUA → MING: four edits
    [InlineData("Chang Wen-huaii", 1, "NAME:PARTIAL_FAR")]  // two letters added
    [InlineData("Chang Wen-huaii", 2, "NAME:PARTIAL_NEAR")]
    [InlineData("Chang Wen-ming", 2, "NAME:PARTIAL_FAR")]
    [InlineData("Chang Wen-huai", 0, "NAME:PARTIAL_FAR")]
    public void The_name_distance_is_the_lowest_edit_distance_between_the_names(string profileName, int near, string level)
    {
        var e = new Dictionary<EvidenceGroup, Evidence>
        {
            [EvidenceGroup.Name] = new(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Partial, Strength.None, EvidenceDetails.NotIdenticalAfterNormalization),
        };
        Assert.Equal([level], FellegiSunter.Levels(e, Customer(), ListPerson(profileName), Set with { NearNameEditDistance = near }));
        if (near == 1) Assert.Equal([level], FellegiSunter.Levels(e, Customer(), ListPerson(profileName)));
    }

    // Weights: the sum of the terms.

    [Fact]
    public void The_weight_sums_one_term_a_group_and_lists_an_unweighted_level_at_zero()
    {
        var e = new Dictionary<EvidenceGroup, Evidence>
        {
            [EvidenceGroup.Name] = new(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Exact),
            [EvidenceGroup.Gender] = new(EvidenceGroup.Gender, Direction.Prerequisite, ComparisonStatus.Exact),
            [EvidenceGroup.Nationality] = new(EvidenceGroup.Nationality, Direction.Prerequisite, ComparisonStatus.Exact),
            [EvidenceGroup.DateOfBirth] = new(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Partial, Strength.Low),
            [EvidenceGroup.Address] = new(EvidenceGroup.Address, Direction.Neutral, ComparisonStatus.Uncertain),
        };
        var w = FellegiSunter.Weigh(e, Customer(), ListPerson(dobs: [new PartialDate(1980)]), Set);
        Assert.Equal(
            [new MatchWeightTerm("NAME:EXACT", 0.8, 0.0125, 6), new MatchWeightTerm("GENDER:EXACT", null, null, 0),
             new MatchWeightTerm("NATIONALITY:EXACT", 0.8, 0.2, 2), new MatchWeightTerm("DATE_OF_BIRTH:YEAR", 0.8, 0.1, 3)],
            w.Terms.Select(t => t with { Weight = Math.Round(t.Weight, 12) }));
        Assert.Equal(("fs-test-1", 11.0), (w.ParameterVersion, Math.Round(w.Total, 12)));
    }

    [Fact]
    public void Two_negative_terms_sum_to_their_total()
    {
        var e = new Dictionary<EvidenceGroup, Evidence>
        {
            [EvidenceGroup.Name] = new(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Partial, Strength.None, EvidenceDetails.NotIdenticalAfterNormalization),
            [EvidenceGroup.Nationality] = new(EvidenceGroup.Nationality, Direction.Prerequisite, ComparisonStatus.Conflict),
        };
        var w = FellegiSunter.Weigh(e, Customer(), ListPerson(), Set);
        Assert.Equal([("NAME:PARTIAL_FAR", -3.0), ("NATIONALITY:DIFFERENT", -6.0)], w.Terms.Select(t => (t.Level, Math.Round(t.Weight, 12))));
        Assert.Equal(-9, w.Total, 12);
    }

    // The decision table under Set.

    private const string Base = "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER";

    [Theory]
    // NAME:PARTIAL_FAR −3 and NATIONALITY:DIFFERENT −6: total −9, two informative negatives.
    [InlineData("concludes", IdentityDecision.NoMatch, 6, null, "FS_WEIGHT_NO_MATCH," + Base)]
    [InlineData("total below, one informative negative", IdentityDecision.Review, 6, null, Base)]
    // The cut-off at −3: NAME:PARTIAL_FAR −3 is at it, so still informative (−4 above: one negative; −1 below: "concludes").
    [InlineData("two negatives, one at the cut-off", IdentityDecision.NoMatch, 6, null, "FS_WEIGHT_NO_MATCH," + Base)]
    [InlineData("two negatives, total above the threshold", IdentityDecision.Review, 6, null, Base)]
    // A Profile birth month agrees (MEDIUM, unweighted): total −9 but MEDIUM support.
    [InlineData("MEDIUM support", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY,NO_BILATERAL_DIRECT_IDENTIFIER")]
    // A Profile birth year agrees (LOW, +3): total −6, at the threshold.
    [InlineData("LOW support only", IdentityDecision.NoMatch, 5, null, "FS_WEIGHT_NO_MATCH,PARTIAL_SUPPORT_ONLY,NO_BILATERAL_DIRECT_IDENTIFIER")]
    [InlineData("source-quality concern", IdentityDecision.Review, 6, null, Base)]
    [InlineData("calendar pattern", IdentityDecision.Review, 6, null, "NO_NON_PREREQUISITE_SUPPORT,DOB_CALENDAR_YEAR_PATTERN")]
    [InlineData("scattered birth dates", IdentityDecision.Review, 6, null, Base)]
    [InlineData("a gate rule fires", IdentityDecision.NoMatch, null, "GENDER_CONFLICT", "GENDER_CONFLICT")]
    [InlineData("direct document match", IdentityDecision.Match, null, null, "DIRECT_DOCUMENT_MATCH,UNIQUE_IDENTIFIER_AGREEMENT")]
    [InlineData("non-person record", IdentityDecision.Review, null, null, "NON_PERSON_SUBJECT_REVIEW")]
    // MATCH by the weight where the direct name and birth match does not apply: the name one letter off (NAME:PARTIAL_NEAR
    // −1, not informative at −2), NATIONALITY:EXACT 2, DATE_OF_BIRTH:DAY 6 (HIGH): total 7, at or above 5.
    [InlineData("MATCH: a full birth date", IdentityDecision.Match, null, null, "FS_WEIGHT_MATCH,PARTIAL_SUPPORT_ONLY")]
    // The same pair with the cut-off at −1 (NAME:PARTIAL_NEAR −1 at it) and at −0.5 (the term below it): an informative negative term blocks.
    [InlineData("MATCH guard: a negative term at the cut-off", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY")]
    [InlineData("MATCH guard: a negative term below the cut-off", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY")]
    // The same name and full birth date: the direct rule applies and declines (no gender, a romanised name), so NAME:EXACT 6,
    // NATIONALITY:EXACT 2 and DATE_OF_BIRTH:DAY 6, total 14 at or above 10, conclude nothing: the row decides.
    [InlineData("MATCH closed: the direct name and birth match declined", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY,DIRECT_NAME_BIRTH_NOT_MET")]
    // Threshold 5: NAME:EXACT 6 and NATIONALITY:EXACT 2 make 8, but no discriminating group agrees.
    [InlineData("MATCH guard: only prerequisites agree", IdentityDecision.Review, 6, null, Base)]
    // An agreeing passport (DOCUMENT:AGREES 6): total 14, but the direct document match's counter-evidence stands.
    [InlineData("MATCH guard: death before account opening", IdentityDecision.ProbableMatch, 2, null, "UNIQUE_IDENTIFIER_AGREEMENT,DEATH_BEFORE_ACCOUNT_OPENING")]
    [InlineData("MATCH guard: calendar pattern", IdentityDecision.ProbableMatch, 2, null, "UNIQUE_IDENTIFIER_AGREEMENT,DOB_CALENDAR_YEAR_PATTERN")]
    // Threshold 5: NAME:PARTIAL_FAR −3, NATIONALITY:EXACT 2, DATE_OF_BIRTH:DAY 6 make 5, with an informative negative term.
    [InlineData("MATCH guard: a negative term", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY")]
    [InlineData("MATCH guard: source-quality concern", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY")]
    // The set's policy parameters. NoMatchBlockingSupport: the birth month (MEDIUM) blocks under MEDIUM, not under HIGH;
    // the birth year (LOW, +3, total −6) blocks under LOW.
    [InlineData("blocking HIGH: MEDIUM support", IdentityDecision.NoMatch, 5, null, "FS_WEIGHT_NO_MATCH,PARTIAL_SUPPORT_ONLY,NO_BILATERAL_DIRECT_IDENTIFIER")]
    [InlineData("blocking LOW: LOW support", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY,NO_BILATERAL_DIRECT_IDENTIFIER")]
    // MatchSupportStrength (HIGH or UNIQUE only): NAME:EXACT 6, NATIONALITY:EXACT 2, DATE_OF_BIRTH:YEAR 3 make 11 with
    // LOW support only, no MATCH; a full birth date (HIGH) does not reach UNIQUE.
    [InlineData("MATCH support HIGH: a birth year", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY,NO_BILATERAL_DIRECT_IDENTIFIER")]
    [InlineData("MATCH support UNIQUE: a full birth date", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY")]
    // DiscriminatingGroups: the full birth date (HIGH) counts only while DATE_OF_BIRTH is listed.
    [InlineData("discriminating DOCUMENT only: a full birth date", IdentityDecision.Review, 5, null, "PARTIAL_SUPPORT_ONLY")]
    public void The_weight_concludes_only_under_its_guards(string cell, IdentityDecision decision, int? row, string? hard, string codes)
    {
        var passport = new Document("PASSPORT", "P1234567", "TW");
        var unparseable = new[] { $"{Findings.Unparseable}:Date of Birth" };
        var (s, p, set) = cell switch
        {
            "total below, one informative negative" => (Customer(), ListPerson(), Set with { InformativeNegativeWeight = -4 }),
            "two negatives, total above the threshold" => (Customer(), ListPerson(), Set with { NoMatchAtOrBelow = -10 }),
            "MEDIUM support" => (Customer(), ListPerson(dobs: [new PartialDate(1980, 5)]), Set),
            "LOW support only" => (Customer(), ListPerson(dobs: [new PartialDate(1980)]), Set),
            "source-quality concern" => (Customer(), ListPerson() with { Findings = unparseable }, Set),
            "calendar pattern" => (Customer(), ListPerson(dobs: [new PartialDate(1991, 5, 20)]), Set),
            "scattered birth dates" => (Customer(), ListPerson(dobs: [new PartialDate(1979), new PartialDate(1980), new PartialDate(1981)]), Set),
            "a gate rule fires" => (Customer(Gender.Male), ListPerson() with { Gender = Gender.Female }, Set),
            "direct document match" => (Customer() with { Document = passport }, ListPerson("Chang Wen-hua", "TW") with { Documents = [passport] }, Set),
            "non-person record" => (Customer(), ListPerson() with { RecordType = "Organization" }, Set),
            "MATCH: a full birth date" => (Customer(), ListPerson("Chang Wen-huai", "TW", Born), Set with { MatchAtOrAbove = 5, InformativeNegativeWeight = -2 }),
            "MATCH guard: a negative term at the cut-off" => (Customer(), ListPerson("Chang Wen-huai", "TW", Born), Set with { MatchAtOrAbove = 5, InformativeNegativeWeight = -1 }),
            "MATCH guard: a negative term below the cut-off" => (Customer(), ListPerson("Chang Wen-huai", "TW", Born), Set with { MatchAtOrAbove = 5, InformativeNegativeWeight = -0.5 }),
            "two negatives, one at the cut-off" => (Customer(), ListPerson(), Set with { InformativeNegativeWeight = -3 }),
            "MATCH closed: the direct name and birth match declined" => (Customer(), ListPerson("Chang Wen-hua", "TW", Born), Set),
            "MATCH guard: only prerequisites agree" => (Customer(), ListPerson("Chang Wen-hua", "TW"), Set with { MatchAtOrAbove = 5 }),
            "MATCH guard: death before account opening" => (Customer() with { Document = passport, AccountOpenedOn = new PartialDate(2021, 1, 1) },
                ListPerson("Chang Wen-hua", "TW") with { Documents = [passport], DateOfDeath = new PartialDate(2020, 1, 1) }, Set),
            "MATCH guard: calendar pattern" => (Customer() with { Document = passport }, ListPerson("Chang Wen-hua", "TW", new PartialDate(1991, 5, 20)) with { Documents = [passport] }, Set),
            "MATCH guard: a negative term" => (Customer(), ListPerson("Chang Wen-ming", "TW", Born), Set with { MatchAtOrAbove = 5 }),
            "MATCH guard: source-quality concern" => (Customer(), ListPerson("Chang Wen-hua", "TW", Born) with { Findings = unparseable }, Set),
            "blocking HIGH: MEDIUM support" => (Customer(), ListPerson(dobs: [new PartialDate(1980, 5)]), Set with { NoMatchBlockingSupport = Strength.High }),
            "blocking LOW: LOW support" => (Customer(), ListPerson(dobs: [new PartialDate(1980)]), Set with { NoMatchBlockingSupport = Strength.Low }),
            "MATCH support HIGH: a birth year" => (Customer(), ListPerson("Chang Wen-hua", "TW", new PartialDate(1980)), Set),
            "MATCH support UNIQUE: a full birth date" => (Customer(), ListPerson("Chang Wen-hua", "TW", Born), Set with { MatchSupportStrength = Strength.Unique }),
            "discriminating DOCUMENT only: a full birth date" => (Customer(), ListPerson("Chang Wen-hua", "TW", Born), Set with { DiscriminatingGroups = [EvidenceGroup.Document] }),
            _ => (Customer(), ListPerson(), Set),
        };
        var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf, matchWeight: set);
        Assert.Equal((decision, row, hard, codes), (r.Decision, r.Stage3Row, r.HardConflict, string.Join(",", r.ReasonCodes)));
        Assert.Equal(cell == "non-person record" ? null : "fs-test-1", r.MatchWeight?.ParameterVersion);
    }

    [Fact]
    public void An_entity_subject_is_decided_as_without_the_weight_and_carries_none()
    {
        var s = Customer() with { PartyType = "公司" };
        var r = IdentityDecisionPolicy.Decide(s, ListPerson(), [], AsOf, matchWeight: Set);
        var without = IdentityDecisionPolicy.Decide(s, ListPerson(), [], AsOf);
        Assert.Equal((without.Decision, without.Stage3Row, string.Join(",", without.ReasonCodes)), (r.Decision, r.Stage3Row, string.Join(",", r.ReasonCodes)));
        Assert.DoesNotContain(ReasonCodes.FsWeightNoMatch, r.ReasonCodes);
        Assert.Null(r.MatchWeight);
    }

    // NAME:EXACT's u where the TW statistics describe the name: the estimated namesakes (factor 5, as the direct name and
    // birth match reads them) over the 23,373,283 people the tables count. 張文華 1,141.8, 阮彥澄 43.2; m stays 0.8.
    [Theory]
    [InlineData("張文華", "TW", true, 1_141.8 / 23_373_283, "NAME_STATISTICS:TW")]
    [InlineData("阮彥澄", "TW", true, 43.2 / 23_373_283, "NAME_STATISTICS:TW")]
    [InlineData("阮彥澄", "JP", true, 0.0125, null)]   // no statistics for the nationality: the set's u
    [InlineData("阮彥澄", "TW", false, 0.0125, null)]  // the set says not to
    public void A_name_the_statistics_describe_takes_its_population_share_as_u(string name, string country, bool frequencyAsU, double u, string? source)
    {
        var e = new Dictionary<EvidenceGroup, Evidence> { [EvidenceGroup.Name] = new(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Exact) };
        var s = Customer(Gender.Male) with { Names = [name], Nationalities = [country] };
        var p = ListPerson(name, country) with { Gender = Gender.Male };
        var term = Assert.Single(FellegiSunter.Weigh(e, s, p, Set with { NameFrequencyAsU = frequencyAsU }).Terms);
        Assert.Equal(("NAME:EXACT", 0.8, source), (term.Level, term.M, term.USource));
        Assert.Equal(u, term.U!.Value, 15);
        Assert.Equal(Math.Log2(0.8 / u), term.Weight, 12);
    }

    // The default set fs-synthetic-2-t1: MATCH at or above 23.61 (user, 2026-12-06), no lower threshold (a document id is
    // no origin: copies of one report about a namesake pass the one-document guard). These two pairs weigh far from 23.61.
    [Theory]
    [InlineData("Chang Wen-ming", "JP", IdentityDecision.Review, 6, Base)]
    [InlineData("Chang Wen-hua", "TW", IdentityDecision.Review, 6, Base)]
    public void The_default_set_has_the_measured_thresholds(string name, string country, IdentityDecision decision, int row, string codes)
    {
        Assert.Equal(((double?)null, 23.61), (FellegiSunterParameters.Default.NoMatchAtOrBelow, FellegiSunterParameters.Default.MatchAtOrAbove));
        var r = IdentityDecisionPolicy.Decide(Customer(), ListPerson(name, country), [], AsOf);
        Assert.Equal((decision, (int?)row, codes, "fs-synthetic-2-t1"), (r.Decision, r.Stage3Row, string.Join(",", r.ReasonCodes), r.MatchWeight!.ParameterVersion));
    }

    // The pair's total weight is exactly `total` under the default set, given the measured lower threshold −7.07 as a
    // supplied set would, with one weighted level (m 0.5, u found near 0.5 / 2^termWeight, a few ulps either way) beside
    // `others`; NAME:EXACT keeps the set's u. Only the input is searched: the decision expected at each total follows from
    // the thresholds.
    private static (FellegiSunterParameters Set, IdentityResult R) AtTotal(double total, string level, double termWeight,
        Dictionary<string, FellegiSunterLevel> others, ScreenedSubject s, SourceProfile p)
    {
        var u = 0.5 / Math.Pow(2, termWeight);
        for (var i = 0; i < 64; i++)
        {
            var set = FellegiSunterParameters.Default with
            {
                Version = "fs-measured-thresholds",
                NoMatchAtOrBelow = -7.07,
                NameFrequencyAsU = false,
                Levels = new Dictionary<string, FellegiSunterLevel>(others) { [level] = new(0.5, u) },
            };
            var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf, matchWeight: set);
            if (r.MatchWeight!.Total == total) return (set, r);
            u = r.MatchWeight.Total > total ? Math.BitIncrement(u) : Math.BitDecrement(u);
        }
        throw new InvalidOperationException($"No u gives the total {total}.");
    }

    // At and just short of each measured threshold (23.61 the default's; −7.07 given as a supplied set would, since the
    // default has none). MATCH side: the full birth date (HIGH) alone weighs (DATE_OF_BIRTH:DAY),
    // the name one letter off (so the direct name and birth match does not apply) and the nationality unweighted; short of
    // 23.61 the pair keeps row 5. NO_MATCH side: NATIONALITY:DIFFERENT
    // log2(0.0125/0.8) = −6 and NAME:PARTIAL_FAR at total + 6 (both informative, at or below −1), no support; short of
    // −7.07 the pair keeps row 6.
    [Theory]
    [InlineData(23.61, IdentityDecision.Match, null, "FS_WEIGHT_MATCH,PARTIAL_SUPPORT_ONLY")]
    [InlineData(23.60, IdentityDecision.Review, 5, "PARTIAL_SUPPORT_ONLY")]
    [InlineData(-7.07, IdentityDecision.NoMatch, 6, "FS_WEIGHT_NO_MATCH," + Base)]
    [InlineData(-7.06, IdentityDecision.Review, 6, Base)]
    public void The_default_thresholds_conclude_at_and_beyond_their_values(double total, IdentityDecision decision, int? row, string codes)
    {
        var (_, r) = total > 0
            ? AtTotal(total, "DATE_OF_BIRTH:DAY", total, [], Customer(), ListPerson("Chang Wen-huai", "TW", Born))
            : AtTotal(total, "NAME:PARTIAL_FAR", total + 6, new() { ["NATIONALITY:DIFFERENT"] = new(0.0125, 0.8) }, Customer(), ListPerson());
        Assert.Equal((decision, row, codes), (r.Decision, r.Stage3Row, string.Join(",", r.ReasonCodes)));
    }

    // Above the MATCH threshold a failing guard leaves the pair as its row decides: the name one letter off weighs
    // log2(0.1/0.8) = −3 (informative), the full birth date 30; total 27.
    [Fact]
    public void Above_the_default_match_threshold_a_failing_guard_leaves_the_row()
    {
        var (set, r) = AtTotal(27, "DATE_OF_BIRTH:DAY", 30, new() { ["NAME:PARTIAL_NEAR"] = new(0.1, 0.8), ["NAME:PARTIAL_FAR"] = new(0.1, 0.8) },
            Customer(), ListPerson("Chang Wen-ming", "TW", Born));
        var without = IdentityDecisionPolicy.Decide(Customer(), ListPerson("Chang Wen-ming", "TW", Born), [], AsOf,
            matchWeight: set with { NoMatchAtOrBelow = null, MatchAtOrAbove = null });
        Assert.Equal((IdentityDecision.Review, (int?)5, "PARTIAL_SUPPORT_ONLY"), (r.Decision, r.Stage3Row, string.Join(",", r.ReasonCodes)));
        Assert.Equal((without.Decision, without.Stage3Row, string.Join(",", without.ReasonCodes)), (r.Decision, r.Stage3Row, string.Join(",", r.ReasonCodes)));
    }

    // A partial file sets each threshold on its own: one left out keeps the default's (23.61, none), one given null turns
    // that side off, one given a value sets it.
    [Theory]
    [InlineData("""{"version":"bank-4"}""", null, 23.61)]
    [InlineData("""{"version":"bank-5","matchAtOrAbove":30}""", null, 30.0)]
    [InlineData("""{"version":"bank-6","noMatchAtOrBelow":-10}""", -10.0, 23.61)]
    [InlineData("""{"version":"bank-7","noMatchAtOrBelow":null}""", null, 23.61)]
    [InlineData("""{"version":"bank-8","matchAtOrAbove":null}""", null, null)]
    [InlineData("""{"version":"bank-10","noMatchAtOrBelow":-7.07,"matchAtOrAbove":null}""", -7.07, null)]
    [InlineData("""{"version":"bank-9","noMatchAtOrBelow":null,"matchAtOrAbove":null}""", null, null)]
    public void A_partial_file_overrides_each_threshold_independently(string json, double? low, double? high)
    {
        var set = FellegiSunterParameters.FromJson(json);
        Assert.Equal((low, high), (set.NoMatchAtOrBelow, set.MatchAtOrAbove));
    }

    // The default set is the trained fs-synthetic-2 with the upper threshold: the tool's file's content with only its
    // version and matchAtOrAbove changed (line endings follow the checkout).
    [Fact]
    public void The_embedded_default_is_the_trained_set_with_its_thresholds()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Aml.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        static string Lf(string text) => text.ReplaceLineEndings("\n");
        var tool = Lf(File.ReadAllText(Path.Combine(root.FullName, "tools", "Aml.MatchEval", "fs-synthetic-2.json")));
        var embedded = Lf(File.ReadAllText(Path.Combine(root.FullName, "src", "Aml.Core", "IdentityAdjudication", "Data", "fs-synthetic-2-t1.json")));
        var withThresholds = tool
            .Replace("\"version\": \"fs-synthetic-2\",", "\"version\": \"fs-synthetic-2-t1\",", StringComparison.Ordinal)
            .Replace("\"matchAtOrAbove\": null,", "\"matchAtOrAbove\": 23.61,", StringComparison.Ordinal);
        Assert.NotEqual(tool, withThresholds);
        Assert.Equal(withThresholds, embedded);
        Assert.Equal(embedded, Lf(EmbeddedTables.Text("fs-synthetic-2-t1.json")));
        // Either line ending reads as the same set.
        Assert.Equal(FellegiSunterParameters.FromJson(embedded).ToJson(), FellegiSunterParameters.FromJson(embedded.Replace("\n", "\r\n", StringComparison.Ordinal)).ToJson());

        var d = FellegiSunterParameters.Default;
        Assert.Equal(("fs-synthetic-2-t1", (double?)null, (double?)23.61, 12), (d.Version, d.NoMatchAtOrBelow, d.MatchAtOrAbove, d.Levels.Count));
        // NAME:EXACT as trained: m 0.7840165721761884, u 0.2805881848580983.
        Assert.Equal(new FellegiSunterLevel(0.7840165721761884, 0.2805881848580983), d.Levels["NAME:EXACT"]);
        // The policy fields the file leaves out take their defaults.
        Assert.Equal((true, 2, -1.0, Strength.Medium, Strength.High, true, 1 - 1e-6, 1, true),
            (d.NameFrequencyAsU, d.MinimumNegativeGroups, d.InformativeNegativeWeight, d.NoMatchBlockingSupport, d.MatchSupportStrength,
             d.SeveralDatesFactor, d.SeveralDatesUBound, d.NearNameEditDistance, d.FarNameTakesNearWeight));
        // No prerequisite and no STATED_* group: what news states is supplementary.
        Assert.Equal("DATE_OF_BIRTH,DOCUMENT,OTHER_IDENTIFIER,EMPLOYMENT,RELATIONSHIP,COMPANY_ASSOCIATION,ADDRESS,TEMPORAL_ROLE,ENTITY_IDENTIFIER",
            string.Join(",", d.DiscriminatingGroups.Select(EnumCodes.Code)));
        Assert.Equal("GENDER>STATED_GENDER;DATE_OF_BIRTH>STATED_BIRTH_DATE>STATED_AGE", string.Join(";", d.Facts.Select(f => string.Join(">", f.Select(EnumCodes.Code)))));
    }

    // The parameter set as JSON.

    [Fact]
    public void A_parameter_set_survives_a_json_round_trip()
    {
        var everyField = Set with
        {
            NameFrequencyAsU = false,
            MinimumNegativeGroups = 3,
            InformativeNegativeWeight = -2,
            NoMatchBlockingSupport = Strength.Low,
            MatchSupportStrength = Strength.Unique,
            DiscriminatingGroups = [EvidenceGroup.Document, EvidenceGroup.DateOfBirth],
            Facts = [[EvidenceGroup.Gender, EvidenceGroup.StatedGender], [EvidenceGroup.DateOfBirth, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate]],
            SeveralDatesFactor = false,
            SeveralDatesUBound = 0.5,
            NearNameEditDistance = 2,
            FarNameTakesNearWeight = false,
        };
        foreach (var set in new[] { Set, everyField, FellegiSunterParameters.Default })
            Assert.Equal(set.ToJson(), FellegiSunterParameters.FromJson(set.ToJson()).ToJson());
        Assert.Contains("\"noMatchBlockingSupport\": \"LOW\"", everyField.ToJson(), StringComparison.Ordinal);
        Assert.Contains("\"STATED_GENDER\"", everyField.ToJson(), StringComparison.Ordinal);
    }

    // A file may be partial: a field it leaves out keeps the default set's value; a levels table replaces the whole default table.
    [Fact]
    public void A_partial_file_takes_the_default_for_each_field_it_leaves_out()
    {
        var versionOnly = FellegiSunterParameters.FromJson("""{"version":"bank-1"}""");
        Assert.Equal((FellegiSunterParameters.Default with { Version = "bank-1" }).ToJson(), versionOnly.ToJson());

        var oneField = FellegiSunterParameters.FromJson("""{"version":"bank-2","nearNameEditDistance":2,"noMatchAtOrBelow":-8}""");
        Assert.Equal((FellegiSunterParameters.Default with { Version = "bank-2", NearNameEditDistance = 2, NoMatchAtOrBelow = -8 }).ToJson(), oneField.ToJson());

        var table = FellegiSunterParameters.FromJson("""{"version":"bank-3","levels":{"NAME:EXACT":{"m":0.8,"u":0.0125}}}""");
        Assert.Equal(["NAME:EXACT"], table.Levels.Keys);
        Assert.Equal((FellegiSunterParameters.Default with { Version = "bank-3", Levels = table.Levels }).ToJson(), table.ToJson());
    }

    // A set built in code reads as a file does: no table given takes the default's; a table given empty is allowed only
    // without a threshold (with every level unweighted the rule would be its guards alone).
    [Fact]
    public void Levels_absent_or_empty_read_the_same_in_code_and_in_a_file()
    {
        Assert.Equal(12, new FellegiSunterParameters { Version = "code" }.Validated().Levels.Count);
        Assert.Equal(12, FellegiSunterParameters.FromJson("""{"version":"file"}""").Levels.Count);
        Assert.Empty(new FellegiSunterParameters { Version = "code", Levels = new Dictionary<string, FellegiSunterLevel>(), NoMatchAtOrBelow = null, MatchAtOrAbove = null }.Validated().Levels);
        Assert.Empty(FellegiSunterParameters.FromJson("""{"version":"file","levels":{},"noMatchAtOrBelow":null,"matchAtOrAbove":null}""").Levels);
        const string refused = "A Fellegi-Sunter parameter set with a threshold needs at least one level: with every level unweighted the rule would be its guards alone.";
        // The default's thresholds stand where a set leaves them out, so an empty table must turn both off.
        Assert.Equal(refused, Assert.Throws<InvalidOperationException>(() => FellegiSunterParameters.FromJson("""{"version":"file","levels":{}}""")).Message);
        Assert.Equal(refused, Assert.Throws<InvalidOperationException>(() =>
            new FellegiSunterParameters { Version = "code", Levels = new Dictionary<string, FellegiSunterLevel>(), MatchAtOrAbove = 5 }.Validated()).Message);
        Assert.Equal(refused, Assert.Throws<InvalidOperationException>(() => FellegiSunterParameters.FromJson("""{"version":"file","levels":{},"noMatchAtOrBelow":-5}""")).Message);
    }

    [Theory]
    [InlineData("""{"levels":{}}""", "The Fellegi-Sunter parameter set has no version.")]
    [InlineData("""{"version":"t","levels":{"NAME:EXACT":{"m":1,"u":0.5}}}""", "Fellegi-Sunter level NAME:EXACT: m and u must each be in (0, 1), not m 1, u 0.5.")]
    [InlineData("""{"version":"t","levels":{"NAME:EXACT":{"m":0.5,"u":0}}}""", "Fellegi-Sunter level NAME:EXACT: m and u must each be in (0, 1), not m 0.5, u 0.")]
    // Threshold signs: a NO_MATCH needs weight against, a MATCH weight for.
    [InlineData("""{"version":"t","noMatchAtOrBelow":2,"matchAtOrAbove":1}""", "NoMatchAtOrBelow must be below 0 (a NO_MATCH needs weight against), not 2.")]
    [InlineData("""{"version":"t","noMatchAtOrBelow":0}""", "NoMatchAtOrBelow must be below 0 (a NO_MATCH needs weight against), not 0.")]
    [InlineData("""{"version":"t","matchAtOrAbove":0}""", "MatchAtOrAbove must be above 0 (a MATCH needs weight for), not 0.")]
    [InlineData("""{"version":"t","noMatchAtOrBelow":-6,"matchAtOrAbove":-1}""", "MatchAtOrAbove must be above 0 (a MATCH needs weight for), not -1.")]
    [InlineData("""{"version":"t","levels":{},"noMatchAtOrBelow":null,"matchAtOrAbove":null,"minimumNegativeGroups":1}""", "MinimumNegativeGroups must be at least 2 (the name alone never concludes), not 1.")]
    [InlineData("""{"version":"t","levels":{},"noMatchAtOrBelow":null,"matchAtOrAbove":null,"informativeNegativeWeight":0}""", "InformativeNegativeWeight must be below 0, not 0.")]
    [InlineData("null", "Not a Fellegi-Sunter parameter set: the file is empty.")]
    // Structurally invalid: no levels object, or a level without its m and u.
    [InlineData("""{"version":"v","levels":null}""", "The Fellegi-Sunter parameter set has no levels: 'levels' is null; give an object of GROUP:LEVEL to { m, u }.")]
    [InlineData("""{"version":"v","levels":{"NAME:EXACT":null}}""", "Fellegi-Sunter level NAME:EXACT is null; give { \"m\": ..., \"u\": ... }.")]
    // The policy parameters and their floors.
    [InlineData("""{"version":"t","noMatchBlockingSupport":"UNIQUE"}""", "NoMatchBlockingSupport must be NONE, LOW, MEDIUM or HIGH (strong support always blocks a NO_MATCH), not UNIQUE.")]
    [InlineData("""{"version":"t","matchSupportStrength":"NONE"}""", "MatchSupportStrength must be HIGH or UNIQUE (a MATCH needs direct evidence), not NONE.")]
    [InlineData("""{"version":"t","matchSupportStrength":"LOW"}""", "MatchSupportStrength must be HIGH or UNIQUE (a MATCH needs direct evidence), not LOW.")]
    [InlineData("""{"version":"t","matchSupportStrength":"MEDIUM"}""", "MatchSupportStrength must be HIGH or UNIQUE (a MATCH needs direct evidence), not MEDIUM.")]
    [InlineData("""{"version":"t","discriminatingGroups":["DOCUMENT","STATED_BIRTH_DATE"]}""", "DiscriminatingGroups cannot hold STATED_BIRTH_DATE: what news states is supplementary and never concludes a MATCH.")]
    [InlineData("""{"version":"t","discriminatingGroups":["STATED_AGE"]}""", "DiscriminatingGroups cannot hold STATED_AGE: what news states is supplementary and never concludes a MATCH.")]
    [InlineData("""{"version":"t","discriminatingGroups":[]}""", "DiscriminatingGroups must name at least one evidence group.")]
    [InlineData("""{"version":"t","discriminatingGroups":null}""", "DiscriminatingGroups must name at least one evidence group.")]
    [InlineData("""{"version":"t","discriminatingGroups":["DOCUMENT","NAME"]}""", "DiscriminatingGroups cannot hold NAME: the name, gender and nationality alone never conclude.")]
    [InlineData("""{"version":"t","discriminatingGroups":["NATIONALITY"]}""", "DiscriminatingGroups cannot hold NATIONALITY: the name, gender and nationality alone never conclude.")]
    // Facts: exactly the two restatement families, the structured group first; only the stated groups' order is free.
    [InlineData("""{"version":"t","facts":null}""", Families)]
    [InlineData("""{"version":"t","facts":[]}""", Families)]
    [InlineData("""{"version":"t","facts":[null]}""", Families)]
    [InlineData("""{"version":"t","facts":[["GENDER","STATED_GENDER"]]}""", Families)]                                                         // the birth family dropped
    [InlineData("""{"version":"t","facts":[["NATIONALITY","DATE_OF_BIRTH"],["GENDER","STATED_GENDER"]]}""", Families)]                         // unrelated groups joined
    [InlineData("""{"version":"t","facts":[["GENDER","STATED_GENDER"],["DATE_OF_BIRTH","STATED_AGE"]]}""", Families)]                          // a stated group left out
    [InlineData("""{"version":"t","facts":[["GENDER","STATED_GENDER"],["DATE_OF_BIRTH","STATED_BIRTH_DATE","STATED_AGE","NATIONALITY"]]}""", Families)] // another group added
    [InlineData("""{"version":"t","facts":[["STATED_GENDER","GENDER"],["DATE_OF_BIRTH","STATED_BIRTH_DATE","STATED_AGE"]]}""", Families)]       // the stated group first
    [InlineData("""{"version":"t","facts":[["STATED_AGE","DATE_OF_BIRTH","STATED_BIRTH_DATE"],["GENDER","STATED_GENDER"]]}""", Families)]
    [InlineData("""{"version":"t","facts":[["GENDER","STATED_GENDER"],["GENDER","STATED_GENDER"]]}""", Families)]
    [InlineData("""{"version":"t","facts":[["GENDER","GENDER"],["DATE_OF_BIRTH","STATED_BIRTH_DATE","STATED_AGE"]]}""", Families)]
    [InlineData("""{"version":"t","severalDatesUBound":1}""", "SeveralDatesUBound must be in (0, 1), not 1.")]
    [InlineData("""{"version":"t","severalDatesUBound":0}""", "SeveralDatesUBound must be in (0, 1), not 0.")]
    [InlineData("""{"version":"t","nearNameEditDistance":-1}""", "NearNameEditDistance must be from 0 to 2, not -1.")]
    [InlineData("""{"version":"t","nearNameEditDistance":3}""", "NearNameEditDistance must be from 0 to 2, not 3.")]
    public void A_parameter_set_that_cannot_work_is_refused_with_what_is_wrong(string json, string message) =>
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => FellegiSunterParameters.FromJson(json)).Message);

    // identity-rules.md#safe-bounds-of-the-parameter-set: an agreement may not weigh against a match (m below u), a
    // difference not toward one (m above u); m equal to u weighs 0 and passes; a partial level may weigh either way.
    // Each row: whether m 0.8 / u 0.1, m 0.5 / u 0.5 and m 0.1 / u 0.8 are refused.
    [Theory]
    [InlineData("NAME:EXACT", false, false, true)]
    [InlineData("NAME:PARTIAL_READING", false, false, false)]
    [InlineData("NAME:PARTIAL_NEAR", false, false, false)]
    [InlineData("NAME:PARTIAL_FAR", false, false, false)]
    [InlineData("NAME:NATIVE_CONFLICT", true, false, false)]
    [InlineData("GENDER:EXACT", false, false, true)]
    [InlineData("GENDER:DIFFERENT", true, false, false)]
    [InlineData("NATIONALITY:EXACT", false, false, true)]
    [InlineData("NATIONALITY:DIFFERENT", true, false, false)]
    [InlineData("DATE_OF_BIRTH:DAY", false, false, true)]
    [InlineData("DATE_OF_BIRTH:MONTH", false, false, true)]
    [InlineData("DATE_OF_BIRTH:YEAR", false, false, true)]
    [InlineData("DATE_OF_BIRTH:WITHIN_TOLERANCE", false, false, false)]
    [InlineData("DOCUMENT:AGREES", false, false, true)]
    [InlineData("DOCUMENT:DIFFERENT", true, false, false)]
    [InlineData("STATED_GENDER:AGREES", false, false, true)]
    [InlineData("STATED_GENDER:DIFFERENT", true, false, false)]
    [InlineData("STATED_AGE:AGREES", false, false, true)]
    [InlineData("STATED_AGE:DIFFERENT", true, false, false)]
    [InlineData("STATED_BIRTH_DATE:AGREES", false, false, true)]
    [InlineData("STATED_BIRTH_DATE:DIFFERENT", true, false, false)]
    [InlineData("TEMPORAL_ROLE:AGE_IMPLAUSIBLE", true, false, false)]
    [InlineData("OTHER_IDENTIFIER:SUPPORT_LOW", false, false, true)]
    [InlineData("EMPLOYMENT:SUPPORT_MEDIUM", false, false, true)]
    [InlineData("RELATIONSHIP:SUPPORT_HIGH", false, false, true)]
    [InlineData("COMPANY_ASSOCIATION:SUPPORT_UNIQUE", false, false, true)]
    [InlineData("ADDRESS:SUPPORT_LOW", false, false, true)]
    [InlineData("ENTITY_IDENTIFIER:SUPPORT_UNIQUE", false, false, true)]
    public void A_level_weighing_against_what_it_states_is_refused(string level, bool above, bool equal, bool below)
    {
        bool Refused(double m, double u) => Record.Exception(() => new FellegiSunterParameters
        {
            Version = "t",
            Levels = new Dictionary<string, FellegiSunterLevel> { [level] = new(m, u) },
        }.Validated()) is InvalidOperationException ex && ex.Message.StartsWith($"Fellegi-Sunter level {level} states ", StringComparison.Ordinal);

        Assert.Equal((above, equal, below), (Refused(0.8, 0.1), Refused(0.5, 0.5), Refused(0.1, 0.8)));
    }

    // The reviewer's set: removing the conflicting document would lower the weight, so with the lower threshold a cancelled
    // conflict could conclude NO_MATCH. The trained default weighs every level by what it states.
    [Fact]
    public void A_difference_weighing_toward_a_match_is_refused_and_the_default_passes()
    {
        const string json = """
            {"version":"fs-review","noMatchAtOrBelow":-5,"levels":{
              "NAME:PARTIAL_FAR":{"m":0.1,"u":0.8},"NATIONALITY:DIFFERENT":{"m":0.1,"u":0.8},"DOCUMENT:DIFFERENT":{"m":0.8,"u":0.1}}}
            """;

        Assert.Equal("Fellegi-Sunter level DOCUMENT:DIFFERENT states a difference and may not weigh toward a match (m above u), not m 0.8, u 0.1.",
            Assert.Throws<InvalidOperationException>(() => FellegiSunterParameters.FromJson(json)).Message);
        Assert.Same(FellegiSunterParameters.Default, FellegiSunterParameters.Default.Validated());
    }

    // The second review's set: the birth year agrees with one of two close Profile years, so its u 0.2 becomes 0.4 above
    // m 0.2. Weighed log2(0.2/0.4) = −1 it would be a second informative negative beside the name one letter off (−3),
    // total −4 at or below −3.5; weighed 0 the total is −3 with one negative, and LOW support leaves row 5.
    [Fact]
    public void An_agreeing_birth_year_whose_u_passes_m_weighs_zero_and_concludes_nothing()
    {
        var set = new FellegiSunterParameters
        {
            Version = "fs-review-2",
            NoMatchAtOrBelow = -3.5,
            InformativeNegativeWeight = -0.5,
            Levels = new Dictionary<string, FellegiSunterLevel> { ["DATE_OF_BIRTH:YEAR"] = new(0.2, 0.2), ["NAME:PARTIAL_NEAR"] = new(0.1, 0.8) },
        }.Validated();
        var r = IdentityDecisionPolicy.Decide(Customer(), ListPerson("Chang Wen-huai", "TW", new PartialDate(1980), new PartialDate(1981)), [], AsOf, matchWeight: set);
        Assert.Equal((IdentityDecision.Review, (int?)5, "PARTIAL_SUPPORT_ONLY,NO_BILATERAL_DIRECT_IDENTIFIER"),
            (r.Decision, r.Stage3Row, string.Join(",", r.ReasonCodes)));
        Assert.Contains(new MatchWeightTerm("DATE_OF_BIRTH:YEAR", 0.2, 0.4, 0), r.MatchWeight!.Terms);
        Assert.Equal(-3, r.MatchWeight.Total, 12);
    }

    // 張文華's share 1,141.8 / 23,373,283 is above m 0.00001: the exact name weighs 0 (log2 would give −2.29), with the u used.
    [Fact]
    public void An_exact_name_whose_population_share_passes_m_weighs_zero()
    {
        var set = new FellegiSunterParameters { Version = "v", Levels = new Dictionary<string, FellegiSunterLevel> { ["NAME:EXACT"] = new(0.00001, 0.00001) } }.Validated();
        var e = new Dictionary<EvidenceGroup, Evidence> { [EvidenceGroup.Name] = new(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Exact) };
        var s = Customer(Gender.Male) with { Names = ["張文華"] };
        var term = Assert.Single(FellegiSunter.Weigh(e, s, ListPerson("張文華", "TW") with { Gender = Gender.Male }, set).Terms);
        Assert.Equal(new MatchWeightTerm("NAME:EXACT", 0.00001, 1_141.8 / 23_373_283, 0, "NAME_STATISTICS:TW"), term);
    }

    // The default set is unchanged: each term is log2(m/u) as before. 張文華's share 1,141.8 / 23,373,283 under NAME:EXACT
    // m 0.7840165721761884 weighs 13.9702; two close Profile dates double DAY's u 0.003619331488183947 (5.4945) and YEAR's
    // u 0.02150308707685757 (3.2647).
    [Theory]
    [InlineData("NAME:EXACT", 13.9702)]
    [InlineData("DATE_OF_BIRTH:DAY", 5.4945)]
    [InlineData("DATE_OF_BIRTH:YEAR", 3.2647)]
    public void The_default_sets_agreeing_terms_keep_their_weight(string level, double weight)
    {
        var d = FellegiSunterParameters.Default.Levels;
        var (e, p, u) = level switch
        {
            "NAME:EXACT" => (new Evidence(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Exact), ListPerson("張文華", "TW") with { Gender = Gender.Male },
                1_141.8 / 23_373_283),
            "DATE_OF_BIRTH:DAY" => (new Evidence(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Exact, Strength.High),
                ListPerson(dobs: [Born, new PartialDate(1981, 1, 1)]), 2 * d[level].U),
            _ => (new Evidence(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Partial, Strength.Low),
                ListPerson(dobs: [new PartialDate(1980), new PartialDate(1981)]), 2 * d[level].U),
        };
        var s = Customer(Gender.Male) with { Names = ["張文華"] };
        var term = Assert.Single(FellegiSunter.Weigh(new Dictionary<EvidenceGroup, Evidence> { [e.Group] = e }, s, p).Terms);
        Assert.Equal((level, d[level].M, u, Math.Log2(d[level].M) - Math.Log2(u)), (term.Level, term.M, term.U!.Value, term.Weight));
        Assert.Equal(weight, Math.Round(term.Weight, 4));
    }

    // identity-rules.md#safe-bounds-of-the-parameter-set: a far name may not weigh more toward a match than a near one.
    [Theory]
    [InlineData(0.9, 0.1, true)]   // +3.17 beside −3
    [InlineData(0.1, 0.8, false)]  // equal
    [InlineData(0.05, 0.8, false)] // −4 beside −3
    public void A_far_name_weighing_above_the_near_name_is_refused(double m, double u, bool refused)
    {
        var set = new FellegiSunterParameters
        {
            Version = "v",
            Levels = new Dictionary<string, FellegiSunterLevel> { ["NAME:PARTIAL_NEAR"] = new(0.1, 0.8), ["NAME:PARTIAL_FAR"] = new(m, u) },
        };
        var ex = Record.Exception(set.Validated);
        Assert.Equal(refused ? "Fellegi-Sunter level NAME:PARTIAL_FAR may not weigh more toward a match than NAME:PARTIAL_NEAR (a farther name is no better agreement), not m 0.9, u 0.1 beside m 0.1, u 0.8." : null,
            ex?.Message);
    }

    // A near name not given weighs 0, so a far name alone may not weigh above 0.
    [Theory]
    [InlineData(0.9, 0.1, true)]   // +3.17
    [InlineData(0.5, 0.5, false)]  // 0
    [InlineData(0.1, 0.8, false)]  // −3
    public void A_far_name_weighing_for_a_match_without_a_near_name_is_refused(double m, double u, bool refused)
    {
        var set = new FellegiSunterParameters { Version = "v", Levels = new Dictionary<string, FellegiSunterLevel> { ["NAME:PARTIAL_FAR"] = new(m, u) } };
        var ex = Record.Exception(set.Validated);
        Assert.Equal(refused ? "Fellegi-Sunter level NAME:PARTIAL_FAR may not weigh more toward a match than NAME:PARTIAL_NEAR (a farther name is no better agreement), not m 0.9, u 0.1 beside NAME:PARTIAL_NEAR not given (weight 0)." : null,
            ex?.Message);
    }

    private const string Families = "Facts must hold exactly one fact per family, gender [GENDER, STATED_GENDER] and birth "
        + "[DATE_OF_BIRTH, STATED_BIRTH_DATE, STATED_AGE], each with all of its groups and no other, the structured group first; "
        + "only the order of the stated groups may change.";

    [Theory]
    [InlineData("""{"version":"t","levels":{"NAME:FUZZY":{"m":0.5,"u":0.5}}}""", "'NAME:FUZZY' is not a Fellegi-Sunter level; the levels are NAME:EXACT, ")]
    [InlineData("""{"version":"t","threshold":1}""", "Not a Fellegi-Sunter parameter set: ")]
    [InlineData("""{"version":""", "Not a Fellegi-Sunter parameter set: ")]
    public void An_unknown_level_or_field_is_refused(string json, string start) =>
        Assert.StartsWith(start, Assert.Throws<InvalidOperationException>(() => FellegiSunterParameters.FromJson(json)).Message, StringComparison.Ordinal);

    // A file of the wrong shape names what is missing or of the wrong type, with its JSON path.
    [Theory]
    [InlineData("""{"version":"v","levels":[]}""", "Path: $.levels")]
    [InlineData("""{"version":"v","noMatchBlockingSupport":"STRONG"}""", "Path: $.noMatchBlockingSupport")]
    [InlineData("""{"version":"v","matchSupportStrength":3}""", "Path: $.matchSupportStrength")]
    // One exact code only: no list, no other casing.
    [InlineData("""{"version":"v","matchSupportStrength":"Low, High"}""", "Path: $.matchSupportStrength")]
    [InlineData("""{"version":"v","matchSupportStrength":"HIGH, UNIQUE"}""", "Path: $.matchSupportStrength")]
    [InlineData("""{"version":"v","noMatchBlockingSupport":"medium"}""", "Path: $.noMatchBlockingSupport")]
    [InlineData("""{"version":"v","noMatchBlockingSupport":"Medium"}""", "Path: $.noMatchBlockingSupport")]
    [InlineData("""{"version":"v","discriminatingGroups":["date_of_birth"]}""", "Path: $.discriminatingGroups[0]")]
    [InlineData("""{"version":"v","discriminatingGroups":["DateOfBirth"]}""", "Path: $.discriminatingGroups[0]")]
    [InlineData("""{"version":"v","discriminatingGroups":["DOCUMENT, ADDRESS"]}""", "Path: $.discriminatingGroups[0]")]
    [InlineData("""{"version":"v","discriminatingGroups":[4]}""", "Path: $.discriminatingGroups[0]")]
    [InlineData("""{"version":"v","discriminatingGroups":["PASSPORT"]}""", "Path: $.discriminatingGroups[0]")]
    [InlineData("""{"version":"v","facts":[["GENDER","SEX"]]}""", "Path: $.facts[0][1]")]
    [InlineData("""{"version":"v","severalDatesFactor":"yes"}""", "Path: $.severalDatesFactor")]
    [InlineData("""{"version":"v","nearNameEditDistance":1.5}""", "Path: $.nearNameEditDistance")]
    [InlineData("""{"version":"v","levels":{"NAME:EXACT":{"m":"high","u":0.1}}}""", "Path: $.levels.NAME:EXACT.m")]
    [InlineData("""{"version":"v","levels":{"NAME:EXACT":0.5}}""", "Path: $.levels.NAME:EXACT")]
    [InlineData("""{"version":"v","levels":{},"minimumNegativeGroups":"two"}""", "Path: $.minimumNegativeGroups")]
    public void A_file_of_the_wrong_shape_is_refused_naming_the_key(string json, string names)
    {
        var message = Assert.Throws<InvalidOperationException>(() => FellegiSunterParameters.FromJson(json)).Message;
        Assert.StartsWith("Not a Fellegi-Sunter parameter set: ", message, StringComparison.Ordinal);
        Assert.Contains(names, message, StringComparison.Ordinal);
    }

    // A number that is not finite never reaches the weight: in the file or in a set built in code.
    [Theory]
    [InlineData("""{"version":"v","levels":{},"matchAtOrAbove":-1e9999}""")]
    [InlineData("""{"version":"v","levels":{},"noMatchAtOrBelow":"NaN"}""")]
    [InlineData("""{"version":"v","levels":{},"informativeNegativeWeight":"-Infinity"}""")]
    [InlineData("""{"version":"v","levels":{"NAME:EXACT":{"m":"NaN","u":0.1}}}""")]
    [InlineData("""{"version":"v","levels":{"NAME:EXACT":{"m":0.5,"u":1e-9999}}}""")]
    public void A_file_with_a_number_that_is_not_finite_is_refused(string json) =>
        Assert.Throws<InvalidOperationException>(() => FellegiSunterParameters.FromJson(json));

    [Theory]
    [InlineData("NoMatchAtOrBelow", double.NaN, "NoMatchAtOrBelow must be a finite number, not NaN.")]
    [InlineData("NoMatchAtOrBelow", double.NegativeInfinity, "NoMatchAtOrBelow must be a finite number, not -Infinity.")]
    [InlineData("MatchAtOrAbove", double.NaN, "MatchAtOrAbove must be a finite number, not NaN.")]
    [InlineData("MatchAtOrAbove", double.PositiveInfinity, "MatchAtOrAbove must be a finite number, not Infinity.")]
    [InlineData("InformativeNegativeWeight", double.NaN, "InformativeNegativeWeight must be a finite number, not NaN.")]
    [InlineData("InformativeNegativeWeight", double.NegativeInfinity, "InformativeNegativeWeight must be a finite number, not -Infinity.")]
    [InlineData("M", double.NaN, "Fellegi-Sunter level NAME:EXACT: m and u must each be in (0, 1), not m NaN, u 0.1.")]
    [InlineData("M", double.PositiveInfinity, "Fellegi-Sunter level NAME:EXACT: m and u must each be in (0, 1), not m Infinity, u 0.1.")]
    [InlineData("U", double.NaN, "Fellegi-Sunter level NAME:EXACT: m and u must each be in (0, 1), not m 0.5, u NaN.")]
    [InlineData("U", double.NegativeInfinity, "Fellegi-Sunter level NAME:EXACT: m and u must each be in (0, 1), not m 0.5, u -Infinity.")]
    public void A_set_with_a_number_that_is_not_finite_is_refused(string field, double value, string message)
    {
        var set = new FellegiSunterParameters { Version = "v", Levels = new Dictionary<string, FellegiSunterLevel> { ["NAME:EXACT"] = new(0.5, 0.1) } };
        set = field switch
        {
            "NoMatchAtOrBelow" => set with { NoMatchAtOrBelow = value },
            "MatchAtOrAbove" => set with { MatchAtOrAbove = value },
            "InformativeNegativeWeight" => set with { InformativeNegativeWeight = value },
            "M" => set with { Levels = new Dictionary<string, FellegiSunterLevel> { ["NAME:EXACT"] = new(value, 0.1) } },
            _ => set with { Levels = new Dictionary<string, FellegiSunterLevel> { ["NAME:EXACT"] = new(0.5, value) } },
        };
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(set.Validated).Message);
    }

    // A set built in code can hold a value its enum does not name (a file cannot: its enums are read by their names).
    [Fact]
    public void A_set_built_in_code_with_a_group_that_is_no_evidence_group_is_refused() =>
        Assert.Equal("DiscriminatingGroups: 99 is not an evidence group.",
            Assert.Throws<InvalidOperationException>((Set with { DiscriminatingGroups = [EvidenceGroup.Document, (EvidenceGroup)99] }).Validated).Message);

    // A difference of logs: finite for the smallest u there is, 2^−1074.
    [Fact]
    public void The_weight_stays_finite_for_any_m_and_u_in_the_open_interval()
    {
        var set = new FellegiSunterParameters
        {
            Version = "v",
            NameFrequencyAsU = false,
            Levels = new Dictionary<string, FellegiSunterLevel> { ["NAME:EXACT"] = new(0.9, 5e-324) },
        }.Validated();
        var e = new Dictionary<EvidenceGroup, Evidence> { [EvidenceGroup.Name] = new(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Exact) };
        var w = FellegiSunter.Weigh(e, Customer(), ListPerson("Chang Wen-hua"), set);
        Assert.True(double.IsFinite(w.Total));
        Assert.Equal(Math.Log2(0.9) + 1074, w.Total, 9);
    }

    // One Profile date keeps the configured u exactly; several multiply it, the product bounded below 1.
    // The factor and its bound are the set's (SeveralDatesFactor, SeveralDatesUBound).
    [Theory]
    [InlineData(1, 0.5, 1e-8, true, 1 - 1e-6, 1e-8, 25.5754)]   // log2(0.5 / 1e-8)
    [InlineData(2, 0.8, 0.1, true, 1 - 1e-6, 0.2, 2.0)]
    [InlineData(2, 0.8, 0.6, true, 1 - 1e-6, 0.999999, 0.0)]     // 1.2 bounded at 1 − 1e-6, above m: an agreement weighs 0
    [InlineData(2, 0.8, 0.6, true, 0.5, 0.6, 0.415)]             // 1.2 capped at 0.5 falls below u 0.6: u stays, log2(0.8 / 0.6)
    [InlineData(2, 0.8, 0.1, false, 1 - 1e-6, 0.1, 3.0)]          // no factor: the set's u
    // The bound only caps the product: never below the set's u. 0.2 capped at 1e-6 would weigh 19.6; it keeps 0.1.
    [InlineData(2, 0.8, 0.1, true, 1e-6, 0.1, 3.0)]
    // fs-synthetic-2 DOB YEAR on two dates, bound 1e-6: the set's u, log2(0.41332212649716327 / 0.02150308707685757) = 4.2647, not 18.657.
    [InlineData(2, 0.41332212649716327, 0.02150308707685757, true, 1e-6, 0.02150308707685757, 4.2647)]
    [InlineData(2, 0.8, 0.1, true, 0.15, 0.15, 2.415)]           // 0.2 capped at 0.15, above u: log2(0.8 / 0.15)
    public void A_birth_date_u_is_exact_for_one_date_and_bounded_only_for_several(int dates, double m, double u, bool factor, double bound, double used, double weight)
    {
        var set = new FellegiSunterParameters
        {
            Version = "v",
            SeveralDatesFactor = factor,
            SeveralDatesUBound = bound,
            Levels = new Dictionary<string, FellegiSunterLevel> { ["DATE_OF_BIRTH:YEAR"] = new(m, u) },
        }.Validated();
        var e = new Dictionary<EvidenceGroup, Evidence>
        {
            [EvidenceGroup.DateOfBirth] = new(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Partial, Strength.Low),
        };
        var term = Assert.Single(FellegiSunter.Weigh(e, Customer(), ListPerson(dobs: [.. Enumerable.Range(1980, dates).Select(y => new PartialDate(y))]), set).Terms);
        Assert.Equal((used, weight), (term.U!.Value, Math.Round(term.Weight, 4)));
    }

    // One term a fact: GENDER restated by STATED_GENDER, DATE_OF_BIRTH by STATED_BIRTH_DATE and STATED_AGE, and without a
    // Profile date STATED_BIRTH_DATE by STATED_AGE. A restating level is listed at 0 with what it restates.
    private static readonly FellegiSunterParameters FactSet = Set with
    {
        NameFrequencyAsU = false,
        MatchAtOrAbove = 17,
        Levels = new Dictionary<string, FellegiSunterLevel>(Set.Levels)
        {
            ["GENDER:EXACT"] = new(0.8, 0.2),
            ["STATED_GENDER:AGREES"] = new(0.8, 0.2),
            ["STATED_AGE:AGREES"] = new(0.8, 0.2),
            ["STATED_BIRTH_DATE:AGREES"] = new(0.8, 0.1),
        },
    };

    [Theory]
    [InlineData("stated gender beside a Profile gender", "GENDER:EXACT=2;STATED_GENDER:AGREES=0 restates GENDER")]
    [InlineData("stated gender without a Profile gender", "STATED_GENDER:AGREES=2")]
    [InlineData("stated age beside a Profile birth date", "DATE_OF_BIRTH:DAY=6;STATED_AGE:AGREES=0 restates DATE_OF_BIRTH")]
    [InlineData("stated age and birth date without a Profile birth date", "STATED_AGE:AGREES=0 restates STATED_BIRTH_DATE;STATED_BIRTH_DATE:AGREES=3")]
    // The set's facts may only reorder the stated groups: the age before the birth date.
    [InlineData("stated age before the birth date", "STATED_AGE:AGREES=2;STATED_BIRTH_DATE:AGREES=0 restates STATED_AGE")]
    public void Each_fact_gives_one_term(string cell, string terms)
    {
        Evidence Exact(EvidenceGroup g) => new(g, g is EvidenceGroup.Gender ? Direction.Prerequisite : Direction.Neutral, ComparisonStatus.Exact);
        Dictionary<EvidenceGroup, Evidence> e = cell switch
        {
            "stated gender beside a Profile gender" =>
                new() { [EvidenceGroup.Gender] = Exact(EvidenceGroup.Gender), [EvidenceGroup.StatedGender] = Exact(EvidenceGroup.StatedGender) },
            "stated gender without a Profile gender" => new()
            {
                [EvidenceGroup.Gender] = new(EvidenceGroup.Gender, Direction.Prerequisite, ComparisonStatus.ProfileMissing),
                [EvidenceGroup.StatedGender] = Exact(EvidenceGroup.StatedGender),
            },
            "stated age beside a Profile birth date" => new()
            {
                [EvidenceGroup.DateOfBirth] = new(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Exact, Strength.High),
                [EvidenceGroup.StatedAge] = Exact(EvidenceGroup.StatedAge),
            },
            _ => new()
            {
                [EvidenceGroup.StatedBirthDate] = new(EvidenceGroup.StatedBirthDate, Direction.Support, ComparisonStatus.Partial, Strength.Low),
                [EvidenceGroup.StatedAge] = Exact(EvidenceGroup.StatedAge),
            },
        };
        var set = cell == "stated age before the birth date"
            ? (FactSet with { Facts = [[EvidenceGroup.Gender, EvidenceGroup.StatedGender], [EvidenceGroup.DateOfBirth, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate]] }).Validated()
            : FactSet;
        var w = FellegiSunter.Weigh(e, Customer(Gender.Male), ListPerson(), set);
        Assert.Equal(terms, string.Join(";", w.Terms.Select(t => $"{t.Level}={Math.Round(t.Weight, 12)}{(t.Restates is { } r ? $" restates {r}" : "")}")));
        Assert.Equal(w.Terms.Sum(t => t.Weight), w.Total);
    }

    // A farther name is never weaker evidence against than a nearer one (FarNameTakesNearWeight, default true): the trained
    // set weighs NAME:PARTIAL_NEAR log2(0.13508504143044048 / 0.6879447826459745) = −2.348 and gives NAME:PARTIAL_FAR nothing.
    [Theory]
    [InlineData("trained set", true, 0.13508504143044048, 0.6879447826459745, "NAME:PARTIAL_NEAR")]
    [InlineData("trained set, switch off", false, null, null, null)]
    [InlineData("near name weighs for", true, null, null, null)]     // NEAR m 0.4 > u 0.2: nothing against to borrow
    [InlineData("far name has its own", true, 0.1, 0.8, null)]        // Set's NAME:PARTIAL_FAR stands
    public void A_far_name_without_parameters_takes_the_near_names_term_against(string cell, bool borrow, double? m, double? u, string? from)
    {
        var e = new Dictionary<EvidenceGroup, Evidence>
        {
            [EvidenceGroup.Name] = new(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Partial, Strength.None, EvidenceDetails.NotIdenticalAfterNormalization),
        };
        var set = cell switch
        {
            "near name weighs for" => new FellegiSunterParameters { Version = "v", Levels = new Dictionary<string, FellegiSunterLevel> { ["NAME:PARTIAL_NEAR"] = new(0.4, 0.2) } },
            "far name has its own" => Set,
            _ => FellegiSunterParameters.Default with { FarNameTakesNearWeight = borrow },
        };
        var term = Assert.Single(FellegiSunter.Weigh(e, Customer(), ListPerson("Chang Wen-ming"), set).Terms);
        Assert.Equal(("NAME:PARTIAL_FAR", m, u, from), (term.Level, term.M, term.U, term.ParametersFrom));
        Assert.Equal(m is { } mm && u is { } uu ? Math.Log2(mm / uu) : 0, term.Weight, 12);
        if (cell == "trained set") Assert.Equal(-2.348, term.Weight, 3);
    }

    // Notes the notes rules read (customer DOB, no Profile DOB, a Latin name) but could not read whole: cut by the reader, or
    // over ProfileNotes.MaxCharacters and not read. Either is strong counter-evidence (identity-adjudication.md#birth-date-stated-in-the-profile-notes).
    private static SourceProfile WithNotes(SourceProfile p, string gap)
    {
        const string text = "Chang Wen-huai was charged in 2005.";
        var raw = gap == "over cap" ? ("Profile: " + text + " ").PadRight(ProfileNotes.MaxCharacters + 1, 'x') : "Profile: " + text;
        return p with
        {
            Notes = new ProfileNotes(raw, "名單資料_1.txt:20", [new ProfileNotePart("Profile", text)]),
            Findings = gap == "cut" ? [Findings.NotesTruncated] : [],
        };
    }

    private static string? GapCode(string gap) => gap switch { "cut" => Findings.NotesTruncated, "over cap" => Findings.NotesUnparseable, _ => null };

    // The pair of the contrast below with the document on both sides: no direct match (the name one letter off), the weight 7
    // at or above 5 concludes FS_WEIGHT_MATCH on notes read whole; notes not read whole block it and the agreeing document
    // keeps the pair on row 2.
    [Theory]
    [InlineData("whole")]
    [InlineData("cut")]
    [InlineData("over cap")]
    public void Notes_not_read_whole_block_the_weight_match(string gap)
    {
        var set = Set with { MatchAtOrAbove = 5, InformativeNegativeWeight = -2 };
        var id = new Document("PASSPORT", "P1234567", "TW");
        var (s, p) = (Customer() with { Document = id }, WithNotes(ListPerson("Chang Wen-huai", "TW") with { Documents = [id] }, gap));
        var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf, matchWeight: set);
        Assert.Equal(7, r.MatchWeight!.Total, 12);
        if (GapCode(gap) is not { } code)
            Assert.Equal((IdentityDecision.Match, ReasonCodes.FsWeightMatch), (r.Decision, r.ReasonCodes[0]));
        else
        {
            Assert.Equal((IdentityDecision.ProbableMatch, (int?)Stage3Rows.UniqueIdentifier), (r.Decision, r.Stage3Row));
            Assert.Equal([ReasonCodes.UniqueIdentifierAgreement, code], r.ReasonCodes);
        }
    }

    // As the contrast below, the agreeing document assumed: notes not read whole block the weight's MATCH there too, so the
    // contrast says the row 2 Decide would give, never MATCH.
    [Theory]
    [InlineData("cut")]
    [InlineData("over cap")]
    public void Notes_not_read_whole_block_the_weight_match_the_contrast_would_say(string gap)
    {
        var set = Set with { MatchAtOrAbove = 5, InformativeNegativeWeight = -2 };
        var (s, p) = (Customer(), WithNotes(ListPerson("Chang Wen-huai", "TW"), gap));
        var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf, matchWeight: set);
        Assert.Equal(6, r.Stage3Row);
        var agree = Assert.Single(IdentityDecisionPolicy.Contrast(r, s, p, [], AsOf, matchWeight: set), c => c is { Field: EvidenceGroup.Document, Assumption: Assumption.Agree });
        Assert.Equal(((int?)Stage3Rows.UniqueIdentifier, IdentityDecision.ProbableMatch), (agree.Stage3Row, agree.Decision));
    }

    // An agreeing document is assumed: the name one letter off (no direct document match) weighs −1, above the informative
    // −2; nationality 2 and DOCUMENT:AGREES 6 make 7, at or above the threshold 5. Decide would conclude FS_WEIGHT_MATCH, so the contrast says it.
    [Fact]
    public void The_contrast_with_an_agreeing_document_says_the_weight_match_decide_would_give()
    {
        var set = Set with { MatchAtOrAbove = 5, InformativeNegativeWeight = -2 };
        var (s, p) = (Customer(), ListPerson("Chang Wen-huai", "TW"));
        var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf, matchWeight: set);
        Assert.Equal(6, r.Stage3Row);
        var agree = Assert.Single(IdentityDecisionPolicy.Contrast(r, s, p, [], AsOf, matchWeight: set), c => c is { Field: EvidenceGroup.Document, Assumption: Assumption.Agree });
        Assert.Equal(((int?)null, IdentityDecision.Match, ReasonCodes.FsWeightMatch, $"若同類證件相符：身分判斷依比對權重為同一人 {ReasonCodes.FsWeightMatch}（MATCH）"),
            (agree.Stage3Row, agree.Decision, agree.ReasonCode, agree.Text));
    }

    // As given: NAME:EXACT 6 and NATIONALITY:DIFFERENT −6 make 0, row 6 (the Profile holds no document). A conflicting
    // document is assumed: DOCUMENT:DIFFERENT log2(0.0125/0.8) = −6 makes −6, at the threshold, with two informative
    // negatives and no support. The weight's NO_MATCH (stage 3 row 1 by the document conflict) is said as the weight's.
    [Fact]
    public void The_contrast_with_a_conflicting_document_says_the_weight_no_match_decide_would_give()
    {
        var set = Set with { Levels = new Dictionary<string, FellegiSunterLevel>(Set.Levels) { ["DOCUMENT:DIFFERENT"] = new(0.0125, 0.8) } };
        var (s, p) = (Customer() with { Document = new Document("PASSPORT", "P1234567", "TW") }, ListPerson("Chang Wen-hua", "JP"));
        var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf, matchWeight: set);
        Assert.Equal((IdentityDecision.Review, (int?)6, 0.0), (r.Decision, r.Stage3Row, r.MatchWeight!.Total));
        var conflict = Assert.Single(IdentityDecisionPolicy.Contrast(r, s, p, [], AsOf, matchWeight: set), c => c is { Field: EvidenceGroup.Document, Assumption: Assumption.Conflict });
        Assert.Equal(((int?)1, IdentityDecision.NoMatch, ReasonCodes.FsWeightNoMatch, $"若同類證件不符：身分判斷依比對權重為不是同一人 {ReasonCodes.FsWeightNoMatch}（NO_MATCH）"),
            (conflict.Stage3Row, conflict.Decision, conflict.ReasonCode, conflict.Text));
    }

    // Name 6, gender 2, nationality 2, full birth date 6: 16, under the MATCH threshold 17. The news restating the gender
    // or the age would make it 18 if counted; the pair stays at row 4.
    [Theory]
    [InlineData("負責人張文華（男）涉嫌", "STATED_GENDER")]
    [InlineData("負責人張文華45歲涉嫌", "STATED_AGE")]
    public void A_news_value_restating_a_compared_field_does_not_reach_the_match_threshold(string text, string restating)
    {
        var s = Customer(Gender.Male);
        var p = ListPerson("Chang Wen-hua", "TW", Born) with { Names = ["Chang Wen-hua", "張文華"], Gender = Gender.Male };
        var r = IdentityDecisionPolicy.Decide(s, p, [new NewsItem("1", "DOC1", "標題", "某報", new PartialDate(2026, 3, 1), text)], AsOf, matchWeight: FactSet);
        Assert.Equal((IdentityDecision.ProbableMatch, (int?)4), (r.Decision, r.Stage3Row));
        Assert.Equal(16, r.MatchWeight!.Total, 12);
        Assert.Contains(r.MatchWeight.Terms, t => t.Level.StartsWith(restating + ":", StringComparison.Ordinal) && t.Weight == 0 && t.Restates is not null);
    }

    // What the concluding pair shows: the explanation, the evidence score, the catalog, the lineage and the Case status.

    private static CaseInput ConcludingCase(string given = "Wen-ming", string country = "Japan", string? born = null) => TxtCaseReader.ReadFiles(new Dictionary<string, string>
    {
        ["客戶-背景資料.txt"] = string.Join('\n',
            "基本資料", "客戶號碼", "C1234567", "客戶別名", "-", "性別", "-", "客戶名稱", "Chang Wen-hua", "出生日期", "1980/5/20",
            "證件種類", "-", "國籍 1", "Taiwan", "發照地", "-", "本地名稱", "張文華", "出生地點", "-", "證件號碼", "-", "國籍 2", "-",
            "詳細資料", "客戶類型", "個人", "職業", "服務業(7)", "職稱", "", "稅號/統一編號", "-", "年收入", "0") + "\n",
        ["案件資訊.txt"] = "編號\t被偵測到的名字\t資料類別\t關聯方參考號碼\t資料來源\t是否符合名單？\n"
            + "1\tChang Wen-hua\t客戶\t-\t客戶名稱\t-\n\n疑似符合的名單資料\n"
            + "編號\t姓名/名稱\t相似度分數\tSDN禁制類別\t名單資料編號\t是否符合名單？\t理由\tIs RCA?\tName Property\n"
            + "全不符合\t全符合\tPEP\t黑名單\t負面新聞\n"
            + "1\tChang Wen-ming\t90\tDJ PRIMARY\t90000071\t-\t-\t-\t不是\t\t\t\n",
        ["名單資料_90000071.txt"] = string.Join('\n',
            "Profile_ID:\t90000071", "記錄類型:\tPerson", "已故?:\tFalse", "狀態:\tActive",
            "主要名稱:", "編號\t名字\t姓", $"1\t{given}\tChang",
            "國家資料:", "編號\t類型\t國家", $"1\tCitizenship\t{country}",
            born is null ? "" : $"日期:\n編號\t類型\t日期\n1\tDate of Birth\t{born}",
            "類別:", "編號\t描述1\t描述2", "1\tSpecial Interest Person (SIP)\tFraud") + "\n",
    });

    [Fact]
    public void A_concluding_match_is_explained_and_scored()
    {
        // The name one letter off, so the direct name and birth match does not apply: NAME:PARTIAL_NEAR −1 (not informative
        // at −2), NATIONALITY:EXACT 2, DATE_OF_BIRTH:DAY 6: total 7, at or above 5.
        var set = Set with { MatchAtOrAbove = 5, InformativeNegativeWeight = -2 };
        var input = ConcludingCase("Wen-huai", "Taiwan", "1980/5/20");
        var analysis = CaseAnalyzer.Analyze(input, asOf: AsOf, matchWeight: set);
        var identity = Assert.Single(analysis.Hits).Identity;
        Assert.Equal((IdentityDecision.Match, (int?)null, ReasonCodes.FsWeightMatch), (identity.Decision, identity.Stage3Row, identity.ReasonCodes[0]));

        var hit = Assert.Single(ExplanationBuilder.Build(input, analysis, asOf: AsOf, matchWeight: set).Hits);
        Assert.Equal("比對權重判定是同一人（FS_WEIGHT_MATCH）：相符的證據為國籍（NATIONALITY:EXACT，2.00）、出生日期（DATE_OF_BIRTH:DAY，6.00）；"
            + "總權重 7.00，不低於門檻 5.00（參數版本 fs-test-1）；權重是各項權重的總和（每項為 log2(m/u)，表示相符的層級最低為 0），不是機率。"
            + "佐證：出生日期（DATE_OF_BIRTH，強度 HIGH）。", hit.Summary.KeyEvidenceOrGaps);
        Assert.StartsWith("身分判斷：是同一人（MATCH），比對權重達門檻，有高強度佐證且沒有反面證據（FS_WEIGHT_MATCH）；", hit.Summary.Conclusion, StringComparison.Ordinal);

        // The weight's conclusion is the rules'; the evidence score lists the deciding code beside the points, so a reader
        // sees why 25 points stand beside MATCH.
        Assert.Equal([ReasonCodes.FsWeightMatch], hit.EvidenceScore!.Identity.Applied);
        Assert.Equal(25m, hit.EvidenceScore.Identity.Total);
        Unit.Cases.CodeCatalogTests.AssertKnown(input, analysis);
    }

    [Fact]
    public void A_concluding_weight_is_explained_scored_catalogued_and_closes_the_case()
    {
        var input = ConcludingCase();
        var analysis = CaseAnalyzer.Analyze(input, asOf: AsOf, matchWeight: Set);
        var identity = Assert.Single(analysis.Hits).Identity;
        Assert.Equal((IdentityDecision.NoMatch, ReasonCodes.FsWeightNoMatch), (identity.Decision, identity.ReasonCodes[0]));

        var hit = Assert.Single(ExplanationBuilder.Build(input, analysis, asOf: AsOf, matchWeight: Set).Hits);
        Assert.Equal("比對權重判定不是同一人（FS_WEIGHT_NO_MATCH）：不利的證據為姓名（NAME:PARTIAL_FAR，-3.00）、國籍（NATIONALITY:DIFFERENT，-6.00）；"
            + "總權重 -9.00，不高於門檻 -6.00（參數版本 fs-test-1）；權重是各項權重的總和（每項為 log2(m/u)，表示相符的層級最低為 0），不是機率。"
            + "除姓名、國籍、性別等前提條件外，沒有任何佐證。雙方沒有可共同比對的直接識別資料（完整出生日期或證件）。", hit.Summary.KeyEvidenceOrGaps);
        Assert.StartsWith("身分判斷：不是同一人（NO_MATCH，比對權重 FS_WEIGHT_NO_MATCH）；", hit.Summary.Conclusion, StringComparison.Ordinal);

        Assert.Equal([ReasonCodes.FsWeightNoMatch], hit.EvidenceScore!.Identity.Applied);

        Unit.Cases.CodeCatalogTests.AssertKnown(input, analysis);
        Assert.Equal(("IDENTITY_REASON", "IDENTITY_REASON"),
            (CodeCatalog.Find(ReasonCodes.FsWeightNoMatch)?.Kind, CodeCatalog.Find(ReasonCodes.FsWeightMatch)?.Kind));
        // The guards' levels are the set's: each text names the set in force and its default, and states no default as fixed.
        foreach (var code in new[] { ReasonCodes.FsWeightNoMatch, ReasonCodes.FsWeightMatch })
        {
            var text = CodeCatalog.Find(code)!.Description;
            Assert.Contains("取自生效中的參數集（Identity:FellegiSunterParameters，預設為內建的 fs-synthetic-2-t1：由合成案件訓練的 fs-synthetic-2 加上依既有資料統計訂定的上限門檻 23.61，使用者 2026-12-06，沒有下限門檻）", text, StringComparison.Ordinal);
            Assert.DoesNotContain("預設 -1", text, StringComparison.Ordinal);
            Assert.Contains("不利門檻（必須低於 0）", text, StringComparison.Ordinal);
            Assert.EndsWith(code == ReasonCodes.FsWeightNoMatch ? "只有另行提供設有下限門檻的參數集時才會出現此碼。" : "版本記在沿革；各參數的允許範圍見規格的參數表。", text, StringComparison.Ordinal);
        }
        Assert.Contains("下限門檻（必須低於 0）", CodeCatalog.Find(ReasonCodes.FsWeightNoMatch)!.Description, StringComparison.Ordinal);
        Assert.Contains("姓名以外的不利證據不全依據同一份文件（見 FS_WEIGHT_NEGATIVES_ONE_DOCUMENT）", CodeCatalog.Find(ReasonCodes.FsWeightNoMatch)!.Description, StringComparison.Ordinal);
        Assert.Equal("IDENTITY_REASON", CodeCatalog.Find(ReasonCodes.FsWeightNegativesOneDocument)?.Kind);
        Assert.Contains("上限門檻（必須高於 0）", CodeCatalog.Find(ReasonCodes.FsWeightMatch)!.Description, StringComparison.Ordinal);
        Assert.Contains("至少一項佐證在參數集列為具區辨力的證據群組（預設為前提條件與新聞所載值以外的所有群組", CodeCatalog.Find(ReasonCodes.FsWeightMatch)!.Description, StringComparison.Ordinal);

        Assert.Equal(("fs-test-1", "fs-synthetic-2-t1"),
            (AnalysisLineage.Of(input, [], AsOf, "test", matchWeight: Set).MatchWeightParameters, AnalysisLineage.Of(input, [], AsOf, "test").MatchWeightParameters));
    }

    // A set without NAME:PARTIAL_FAR whose NAME:PARTIAL_NEAR weighs log2(0.1/0.8) = −3: the far name borrows it, and the
    // explanation names the level it borrows from; the total and the threshold are as above.
    [Fact]
    public void A_borrowed_term_says_whose_parameters_it_takes()
    {
        var levels = new Dictionary<string, FellegiSunterLevel>(Set.Levels) { ["NAME:PARTIAL_NEAR"] = new(0.1, 0.8) };
        levels.Remove("NAME:PARTIAL_FAR");
        var set = (Set with { Version = "fs-test-borrow", Levels = levels }).Validated();
        var input = ConcludingCase();
        var analysis = CaseAnalyzer.Analyze(input, asOf: AsOf, matchWeight: set);

        var hit = Assert.Single(ExplanationBuilder.Build(input, analysis, asOf: AsOf, matchWeight: set).Hits);
        Assert.StartsWith("比對權重判定不是同一人（FS_WEIGHT_NO_MATCH）：不利的證據為姓名（NAME:PARTIAL_FAR，-3.00，沿用 NAME:PARTIAL_NEAR 的參數）、國籍（NATIONALITY:DIFFERENT，-6.00）；"
            + "總權重 -9.00，不高於門檻 -6.00（參數版本 fs-test-borrow）；", hit.Summary.KeyEvidenceOrGaps, StringComparison.Ordinal);
    }
}
