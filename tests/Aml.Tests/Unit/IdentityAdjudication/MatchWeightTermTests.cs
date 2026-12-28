using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization.NameForms;
using static Aml.Core.SharedKernel.ComparisonStatus;
using static Aml.Core.SharedKernel.EvidenceGroup;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.MatchWeightInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(FellegiSunter))]
public class MatchWeightTermTests
{
    private const Direction Prerequisite = Direction.Prerequisite;
    private const Direction Support = Direction.Support;
    private const Direction Neutral = Direction.Neutral;
    private const Direction Against = Direction.Conflict;
    private const string NotIdentical = EvidenceDetails.NotIdenticalAfterNormalization;

    [Theory]
    [InlineData(Name, Prerequisite, Exact, Strength.None, null, "NAME:EXACT")]
    [InlineData(Name, Prerequisite, Partial, Strength.None, Findings.RomanizationVariant, "NAME:PARTIAL_READING")]
    [InlineData(Name, Prerequisite, Partial, Strength.None, NotIdentical + "（Jaro-Winkler 0.97，Levenshtein 1，SIMILAR）", "NAME:PARTIAL_NEAR", 1)]
    [InlineData(Name, Prerequisite, Partial, Strength.None, NotIdentical + "（Jaro-Winkler 0.90，Levenshtein 2，SIMILAR）", "NAME:PARTIAL_FAR", 2)]
    [InlineData(Name, Prerequisite, Exact, Strength.None, NativeNameConflict, "NAME:NATIVE_CONFLICT")]
    [InlineData(Name, Prerequisite, Partial, Strength.None, "ROMANIZATION_VARIANT；NATIVE_NAME_CONFLICT", "NAME:NATIVE_CONFLICT")]
    [InlineData(Name, Prerequisite, Partial, Strength.None, NameComparison.NotComparableCrossScript, null)]
    [InlineData(Name, Prerequisite, SubjectMissing, Strength.None, null, null)]
    [InlineData(EvidenceGroup.Gender, Prerequisite, Exact, Strength.None, null, "GENDER:EXACT")]
    [InlineData(EvidenceGroup.Gender, Prerequisite, Conflict, Strength.None, GenderConflict, "GENDER:DIFFERENT")]
    [InlineData(EvidenceGroup.Gender, Prerequisite, ProfileMissing, Strength.None, null, null)]
    [InlineData(Nationality, Prerequisite, Exact, Strength.None, null, "NATIONALITY:EXACT")]
    [InlineData(Nationality, Prerequisite, Conflict, Strength.None, null, "NATIONALITY:DIFFERENT")]
    [InlineData(Nationality, Prerequisite, SubjectMissing, Strength.None, null, null)]
    [InlineData(DateOfBirth, Support, Exact, Strength.High, null, "DATE_OF_BIRTH:DAY")]
    [InlineData(DateOfBirth, Support, Partial, Strength.Medium, null, "DATE_OF_BIRTH:MONTH")]
    [InlineData(DateOfBirth, Support, Partial, Strength.Low, BirthYearMatchFullDateNotComparable, "DATE_OF_BIRTH:YEAR")]
    [InlineData(DateOfBirth, Support, Partial, Strength.Low, DobAgreesWithinTolerance, "DATE_OF_BIRTH:WITHIN_TOLERANCE")]
    [InlineData(DateOfBirth, Neutral, Uncertain, Strength.None, DobCalendarYearPattern, null)]
    [InlineData(DateOfBirth, Neutral, Partial, Strength.None, Findings.ProfileMultipleDob, null)]
    [InlineData(DateOfBirth, Against, Conflict, Strength.None, FullDobConflict, null)]
    [InlineData(EvidenceGroup.Document, Support, Exact, Strength.Unique, null, "DOCUMENT:AGREES")]
    [InlineData(EvidenceGroup.Document, Against, Conflict, Strength.None, DocumentIdentityConflict, "DOCUMENT:DIFFERENT")]
    [InlineData(EvidenceGroup.Document, Neutral, Uncertain, Strength.None, null, null)]
    [InlineData(StatedGender, Neutral, Exact, Strength.None, NewsGenderAgrees, "STATED_GENDER:AGREES")]
    [InlineData(StatedGender, Against, Conflict, Strength.None, NewsGenderDifference, "STATED_GENDER:DIFFERENT")]
    [InlineData(StatedGender, Neutral, Uncertain, Strength.None, NewsGenderDifference, null)]
    [InlineData(StatedAge, Neutral, Exact, Strength.None, AgeCompatibleAtReport, "STATED_AGE:AGREES")]
    [InlineData(StatedAge, Against, Conflict, Strength.None, AgeDifferenceAtReport, "STATED_AGE:DIFFERENT")]
    [InlineData(StatedBirthDate, Support, Exact, Strength.Medium, NewsBirthDateAgrees, "STATED_BIRTH_DATE:AGREES")]
    [InlineData(StatedBirthDate, Against, Conflict, Strength.None, NewsBirthDateDifference, "STATED_BIRTH_DATE:DIFFERENT")]
    [InlineData(StatedBirthDate, Neutral, Exact, Strength.None, NewsBirthDateAgrees, null)]
    [InlineData(TemporalRole, Against, Conflict, Strength.None, AgeImplausibleAtDocument, "TEMPORAL_ROLE:AGE_IMPLAUSIBLE")]
    [InlineData(TemporalRole, Neutral, Exact, Strength.None, TemporallyPlausible, null)]
    [InlineData(EvidenceGroup.Address, Support, Exact, Strength.Low, null, "ADDRESS:SUPPORT_LOW")]
    [InlineData(EvidenceGroup.Address, Neutral, Uncertain, Strength.None, null, null)]
    [InlineData(EvidenceGroup.Employment, Support, Exact, Strength.Medium, EvidenceDetails.SameOrganizationSamePeriod, "EMPLOYMENT:SUPPORT_MEDIUM")]
    [InlineData(EvidenceGroup.OtherIdentifier, Support, Exact, Strength.High, null, "OTHER_IDENTIFIER:SUPPORT_HIGH")]
    [InlineData(EntityIdentifier, Support, Exact, Strength.Unique, null, "ENTITY_IDENTIFIER:SUPPORT_UNIQUE")]
    public void Each_compared_group_gives_one_level(EvidenceGroup group, Direction direction, ComparisonStatus status, Strength strength, string? detail, string? level, int? nameDistance = null)
    {
        Assert.Equal(level, FellegiSunter.LevelOf(new Evidence(group, direction, status, strength, detail), () => nameDistance));
        if (level is not null) Assert.Contains(level, FellegiSunter.AllLevels);
    }

    private static readonly Evidence SameName = new(Name, Prerequisite, Exact);
    private static readonly Evidence AnotherName = new(Name, Prerequisite, Partial, Strength.None, NotIdentical);
    private static readonly Evidence SameYear = new(DateOfBirth, Support, Partial, Strength.Low);

    private static Dictionary<EvidenceGroup, Evidence> Groups(params Evidence[] evidence) => evidence.ToDictionary(e => e.Group);

    private static FellegiSunterParameters Only(string level, double m, double u) =>
        new() { Version = "v", Levels = new Dictionary<string, FellegiSunterLevel> { [level] = new(m, u) } };

    [Theory]
    [InlineData("Chang Wen-huai", 1, "NAME:PARTIAL_NEAR")]
    [InlineData("Chang Wen-huaii", 1, "NAME:PARTIAL_FAR")]
    [InlineData("Chang Wen-huaii", 2, "NAME:PARTIAL_NEAR")]
    [InlineData("Chang Wen-huai", 0, "NAME:PARTIAL_FAR")]
    public void The_name_distance_is_the_lowest_edit_distance_between_the_names(string profileName, int near, string level)
    {
        Assert.Equal([level], FellegiSunter.Levels(Groups(AnotherName), WeighedCustomer(), ListPerson(profileName), Set with { NearNameEditDistance = near }));
        if (near == 1) Assert.Equal([level], FellegiSunter.Levels(Groups(AnotherName), WeighedCustomer(), ListPerson(profileName)));
    }

    [Fact]
    public void The_weight_sums_one_term_a_group_and_lists_an_unweighted_level_at_zero()
    {
        var e = Groups(SameName, new(EvidenceGroup.Gender, Prerequisite, Exact), new(Nationality, Prerequisite, Exact), SameYear, new(EvidenceGroup.Address, Neutral, Uncertain));
        var w = FellegiSunter.Weigh(e, WeighedCustomer(), ListPerson(births: new PartialDate(1980)), new(matchWeight: Set));
        Assert.Equal(
            [new MatchWeightTerm("NAME:EXACT", 0.8, 0.0125, 6), new MatchWeightTerm("GENDER:EXACT", null, null, 0),
             new MatchWeightTerm("NATIONALITY:EXACT", 0.8, 0.2, 2), new MatchWeightTerm("DATE_OF_BIRTH:YEAR", 0.8, 0.1, 3)],
            w.Terms.Select(t => t with { Weight = Math.Round(t.Weight, 12) }));
        Assert.Equal(("fs-test-1", 11.0), (w.ParameterVersion, Math.Round(w.Total, 12)));
    }

    private static MatchWeightTerm NameTerm(string name, string country, FellegiSunterParameters set) => Assert.Single(FellegiSunter.Weigh(Groups(SameName),
        WeighedCustomer(Core.SharedKernel.Gender.Male) with { Names = [name], Nationalities = [country] }, ListPerson(name, country) with { Gender = Core.SharedKernel.Gender.Male }, new(matchWeight: set)).Terms);

    [Theory]
    [InlineData("張文華", "TW", true, 1_141.8 / 23_373_283, "NAME_STATISTICS:TW")]
    [InlineData("阮彥澄", "TW", true, 43.2 / 23_373_283, "NAME_STATISTICS:TW")]
    [InlineData("阮彥澄", "JP", true, 0.0125, null)]
    [InlineData("阮彥澄", "TW", false, 0.0125, null)]
    public void A_name_the_statistics_describe_takes_its_population_share_as_u(string name, string country, bool frequencyAsU, double u, string? source)
    {
        var term = NameTerm(name, country, Set with { NameFrequencyAsU = frequencyAsU });
        Assert.Equal(("NAME:EXACT", 0.8, source), (term.Level, term.M, term.USource));
        Assert.Equal(u, term.U!.Value, 15);
        Assert.Equal(Math.Log2(0.8 / u), term.Weight, 12);
    }

    [Fact]
    public void An_exact_name_whose_population_share_passes_m_weighs_zero() =>
        Assert.Equal(new MatchWeightTerm("NAME:EXACT", 0.00001, 1_141.8 / 23_373_283, 0, "NAME_STATISTICS:TW"), NameTerm("張文華", "TW", Only("NAME:EXACT", 0.00001, 0.00001).Validated()));

    [Fact]
    public void The_weight_stays_finite_for_any_m_and_u_in_the_open_interval()
    {
        var set = (Only("NAME:EXACT", 0.9, 5e-324) with { NameFrequencyAsU = false }).Validated();
        var w = FellegiSunter.Weigh(Groups(SameName), WeighedCustomer(), ListPerson("Chang Wen-hua"), new(matchWeight: set));
        Assert.True(double.IsFinite(w.Total));
        Assert.Equal(Math.Log2(0.9) + 1074, w.Total, 9);
    }

    [Theory]
    [InlineData(1, 0.5, 1e-8, true, 1 - 1e-6, 1e-8, 25.5754)]
    [InlineData(2, 0.8, 0.1, true, 1 - 1e-6, 0.2, 2.0)]
    [InlineData(2, 0.8, 0.6, true, 1 - 1e-6, 0.999999, 0.0)]
    [InlineData(2, 0.8, 0.6, true, 0.5, 0.6, 0.415)]
    [InlineData(2, 0.8, 0.1, false, 1 - 1e-6, 0.1, 3.0)]
    [InlineData(2, 0.8, 0.1, true, 1e-6, 0.1, 3.0)]
    [InlineData(2, 0.8, 0.1, true, 0.15, 0.15, 2.415)]
    public void A_birth_date_u_is_exact_for_one_date_and_bounded_only_for_several(int dates, double m, double u, bool factor, double bound, double used, double weight)
    {
        var set = (Only("DATE_OF_BIRTH:YEAR", m, u) with { SeveralDatesFactor = factor, SeveralDatesUBound = bound }).Validated();
        PartialDate[] births = [.. Enumerable.Range(1980, dates).Select(y => new PartialDate(y))];
        var term = Assert.Single(FellegiSunter.Weigh(Groups(SameYear), WeighedCustomer(), ListPerson(births: births), new(matchWeight: set)).Terms);
        Assert.Equal((used, weight), (term.U!.Value, Math.Round(term.Weight, 4)));
    }

    private static readonly Evidence StatedAgeAgrees = new(StatedAge, Neutral, Exact);
    private static readonly Evidence StatedGenderAgrees = new(StatedGender, Neutral, Exact);
    private static readonly Evidence StatedYear = new(StatedBirthDate, Support, Partial, Strength.Low);

    public static TheoryData<string, Evidence, Evidence, bool> Facts() => new()
    {
        { "GENDER:EXACT=2;STATED_GENDER:AGREES=0 restates GENDER", new(EvidenceGroup.Gender, Prerequisite, Exact), StatedGenderAgrees, false },
        { "STATED_GENDER:AGREES=2", new(EvidenceGroup.Gender, Prerequisite, ProfileMissing), StatedGenderAgrees, false },
        { "DATE_OF_BIRTH:DAY=6;STATED_AGE:AGREES=0 restates DATE_OF_BIRTH", new(DateOfBirth, Support, Exact, Strength.High), StatedAgeAgrees, false },
        { "STATED_AGE:AGREES=0 restates STATED_BIRTH_DATE;STATED_BIRTH_DATE:AGREES=3", StatedYear, StatedAgeAgrees, false },
        { "STATED_AGE:AGREES=2;STATED_BIRTH_DATE:AGREES=0 restates STATED_AGE", StatedYear, StatedAgeAgrees, true },
    };

    [Theory]
    [MemberData(nameof(Facts))]
    public void Each_fact_gives_one_term(string terms, Evidence first, Evidence second, bool ageFirst)
    {
        var set = ageFirst ? (FactSet with { Facts = [[EvidenceGroup.Gender, StatedGender], [DateOfBirth, StatedAge, StatedBirthDate]] }).Validated() : FactSet;
        var w = FellegiSunter.Weigh(Groups(first, second), WeighedCustomer(Core.SharedKernel.Gender.Male), ListPerson(), new(matchWeight: set));
        Assert.Equal(terms, string.Join(";", w.Terms.Select(t => $"{t.Level}={Math.Round(t.Weight, 12)}{(t.Restates is { } r ? $" restates {r}" : "")}")));
        Assert.Equal(w.Terms.Sum(t => t.Weight), w.Total);
    }

    public static TheoryData<FellegiSunterParameters, double?, double?, string?, double> FarNames() => new()
    {
        { FellegiSunterParameters.Default, 0.13508504143044048, 0.6879447826459745, "NAME:PARTIAL_NEAR", -2.348 },
        { FellegiSunterParameters.Default with { FarNameTakesNearWeight = false }, null, null, null, 0 },
        { Only("NAME:PARTIAL_NEAR", 0.4, 0.2), null, null, null, 0 },
        { Set, 0.1, 0.8, null, -3 },
    };

    [Theory]
    [MemberData(nameof(FarNames))]
    public void A_far_name_without_parameters_takes_the_near_names_term_against(FellegiSunterParameters set, double? m, double? u, string? from, double weight)
    {
        var term = Assert.Single(FellegiSunter.Weigh(Groups(AnotherName), WeighedCustomer(), ListPerson("Chang Wen-ming"), new(matchWeight: set)).Terms);
        Assert.Equal(("NAME:PARTIAL_FAR", m, u, from), (term.Level, term.M, term.U, term.ParametersFrom));
        Assert.Equal(weight, term.Weight, 3);
        Assert.Equal(m is { } given && u is { } other ? Math.Log2(given / other) : 0, term.Weight, 12);
    }
}
