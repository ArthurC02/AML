using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.SharedKernel;
using Aml.Infra.IdentityAdjudication.MatchWeights;
using static Aml.Core.SharedKernel.EvidenceGroup;
using static Aml.Tests.MatchWeightInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(FellegiSunterParameters))]
public class MatchWeightParameterTests
{
    private const string Families = "Facts must hold exactly one fact per family, gender [GENDER, STATED_GENDER] and birth "
        + "[DATE_OF_BIRTH, STATED_BIRTH_DATE, STATED_AGE], each with all of its groups and no other, the structured group first; "
        + "only the order of the stated groups may change.";
    private const string NoLevel = "A Fellegi-Sunter parameter set with a threshold needs at least one level: with every level unweighted the rule would be its guards alone.";
    private const string NotASet = "Not a Fellegi-Sunter parameter set: ";
    private const string FarAboveNear = "Fellegi-Sunter level NAME:PARTIAL_FAR may not weigh more toward a match than NAME:PARTIAL_NEAR (a farther name is no better agreement), not m 0.9, u 0.1 beside ";

    private static Dictionary<string, FellegiSunterLevel> Levels(string level, double m, double u) => new() { [level] = new(m, u) };

    private static string? Refusal(FellegiSunterParameters set) => Record.Exception(set.Validated) is { } ex ? Assert.IsType<InvalidOperationException>(ex).Message : null;

    private static string FileRefusal(string json) => Assert.Throws<InvalidOperationException>(() => FellegiSunterParameters.FromJson(json)).Message;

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
            DiscriminatingGroups = [EvidenceGroup.Document, DateOfBirth],
            Facts = [[EvidenceGroup.Gender, StatedGender], [DateOfBirth, StatedAge, StatedBirthDate]],
            SeveralDatesFactor = false,
            SeveralDatesUBound = 0.5,
            NearNameEditDistance = 2,
            FarNameTakesNearWeight = false,
        };
        Assert.All([Set, everyField, FellegiSunterParameters.Default], set => Assert.Equal(set.ToJson(), FellegiSunterParameters.FromJson(set.ToJson()).ToJson()));
        Assert.Contains("\"noMatchBlockingSupport\": \"LOW\"", everyField.ToJson(), StringComparison.Ordinal);
        Assert.Contains("\"STATED_GENDER\"", everyField.ToJson(), StringComparison.Ordinal);
    }

    public static TheoryData<string, FellegiSunterParameters> PartialFiles()
    {
        var code = FellegiSunterParameters.Default with { Version = "bank" };
        return new()
        {
            { """{"version":"bank"}""", code },
            { """{"version":"bank","nearNameEditDistance":2,"noMatchAtOrBelow":-8}""", code with { NearNameEditDistance = 2, NoMatchAtOrBelow = -8 } },
            { """{"version":"bank","levels":{"NAME:EXACT":{"m":0.8,"u":0.0125}}}""", code with { Levels = Levels("NAME:EXACT", 0.8, 0.0125) } },
            { """{"version":"bank","matchAtOrAbove":30}""", code with { MatchAtOrAbove = 30 } },
            { """{"version":"bank","noMatchAtOrBelow":-7.07,"matchAtOrAbove":null}""", code with { NoMatchAtOrBelow = -7.07, MatchAtOrAbove = null } },
            { """{"version":"bank","levels":{},"matchAtOrAbove":null}""", code with { Levels = new Dictionary<string, FellegiSunterLevel>(), MatchAtOrAbove = null } },
        };
    }

    [Theory]
    [MemberData(nameof(PartialFiles))]
    public void A_partial_file_takes_the_default_for_each_field_it_leaves_out(string json, FellegiSunterParameters code) =>
        Assert.Equal(code.Validated().ToJson(), FellegiSunterParameters.FromJson(json).ToJson());

    [Fact]
    public void Levels_absent_are_the_twelve_measured_ones_in_code_and_in_a_file()
    {
        Assert.Equal(12, new FellegiSunterParameters { Version = "code" }.Validated().Levels.Count);
        Assert.Equal(12, FellegiSunterParameters.FromJson("""{"version":"file"}""").Levels.Count);
        Assert.Same(FellegiSunterParameters.Default, FellegiSunterParameters.Default.Validated());
        Assert.Equal(["NAME:EXACT"], FellegiSunterParameters.FromJson("""{"version":"file","levels":{"NAME:EXACT":{"m":0.8,"u":0.0125}}}""").Levels.Keys);
        Assert.Empty(new FellegiSunterParameters { Version = "code", Levels = new Dictionary<string, FellegiSunterLevel>(), NoMatchAtOrBelow = null, MatchAtOrAbove = null }.Validated().Levels);
        Assert.Empty(FellegiSunterParameters.FromJson("""{"version":"file","levels":{},"noMatchAtOrBelow":null,"matchAtOrAbove":null}""").Levels);
    }

    [Theory]
    [InlineData("""{"version":"bank-5","matchAtOrAbove":30}""", null, 30.0)]
    [InlineData("""{"version":"bank-7","noMatchAtOrBelow":null}""", null, 23.61)]
    [InlineData("""{"version":"bank-10","noMatchAtOrBelow":-7.07,"matchAtOrAbove":null}""", -7.07, null)]
    public void A_partial_file_overrides_each_threshold_independently(string json, double? low, double? high)
    {
        var set = FellegiSunterParameters.FromJson(json);
        Assert.Equal((low, high), (set.NoMatchAtOrBelow, set.MatchAtOrAbove));
    }

    [Theory]
    [InlineData("""{"version":"v","levels":{},"matchAtOrAbove":-1e9999}""")]
    [InlineData("""{"version":"v","levels":{},"noMatchAtOrBelow":"NaN"}""")]
    [InlineData("""{"version":"v","levels":{"NAME:EXACT":{"m":0.5,"u":1e-9999}}}""")]
    public void A_file_with_a_number_that_is_not_finite_is_refused(string json) => Assert.NotEmpty(FileRefusal(json));

    [Theory]
    [InlineData("""{"levels":{}}""", "The Fellegi-Sunter parameter set has no version.")]
    [InlineData("""{"version":"t","levels":{}}""", NoLevel)]
    [InlineData("""{"version":"t","levels":{},"noMatchAtOrBelow":-5,"matchAtOrAbove":null}""", NoLevel)]
    [InlineData("""{"version":"t","levels":{"NAME:EXACT":{"m":1,"u":0.5}}}""", "Fellegi-Sunter level NAME:EXACT: m and u must each be in (0, 1), not m 1, u 0.5.")]
    [InlineData("""{"version":"t","levels":{"NAME:EXACT":{"m":0.5,"u":0}}}""", "Fellegi-Sunter level NAME:EXACT: m and u must each be in (0, 1), not m 0.5, u 0.")]
    [InlineData("""{"version":"t","levels":{"DOCUMENT:DIFFERENT":{"m":0.8,"u":0.1}}}""",
        "Fellegi-Sunter level DOCUMENT:DIFFERENT states a difference and may not weigh toward a match (m above u), not m 0.8, u 0.1.")]
    [InlineData("""{"version":"fs-review","noMatchAtOrBelow":-5,"levels":{"NAME:PARTIAL_FAR":{"m":0.1,"u":0.8},"NATIONALITY:DIFFERENT":{"m":0.1,"u":0.8},"DOCUMENT:DIFFERENT":{"m":0.8,"u":0.1}}}""",
        "Fellegi-Sunter level DOCUMENT:DIFFERENT states a difference and may not weigh toward a match (m above u), not m 0.8, u 0.1.")]
    [InlineData("""{"version":"t","levels":{},"noMatchAtOrBelow":null,"matchAtOrAbove":null,"minimumNegativeGroups":1}""", "MinimumNegativeGroups must be at least 2 (the name alone never concludes), not 1.")]
    [InlineData("""{"version":"t","levels":{},"noMatchAtOrBelow":null,"matchAtOrAbove":null,"informativeNegativeWeight":0}""", "InformativeNegativeWeight must be below 0, not 0.")]
    [InlineData("""{"version":"file","levels":{},"noMatchAtOrBelow":-5}""", NoLevel)]
    [InlineData("""{"version":"t","noMatchAtOrBelow":0}""", "NoMatchAtOrBelow must be below 0 (a NO_MATCH needs weight against), not 0.")]
    [InlineData("""{"version":"t","matchAtOrAbove":0}""", "MatchAtOrAbove must be above 0 (a MATCH needs weight for), not 0.")]
    [InlineData("""{"version":"t","minimumNegativeGroups":1}""", "MinimumNegativeGroups must be at least 2 (the name alone never concludes), not 1.")]
    [InlineData("""{"version":"t","informativeNegativeWeight":0}""", "InformativeNegativeWeight must be below 0, not 0.")]
    [InlineData("null", "Not a Fellegi-Sunter parameter set: the file is empty.")]
    [InlineData("""{"version":"v","levels":null}""", "The Fellegi-Sunter parameter set has no levels: 'levels' is null; give an object of GROUP:LEVEL to { m, u }.")]
    [InlineData("""{"version":"v","levels":{"NAME:EXACT":null}}""", "Fellegi-Sunter level NAME:EXACT is null; give { \"m\": ..., \"u\": ... }.")]
    [InlineData("""{"version":"t","noMatchBlockingSupport":"UNIQUE"}""", "NoMatchBlockingSupport must be NONE, LOW, MEDIUM or HIGH (strong support always blocks a NO_MATCH), not UNIQUE.")]
    [InlineData("""{"version":"t","matchSupportStrength":"MEDIUM"}""", "MatchSupportStrength must be HIGH or UNIQUE (a MATCH needs direct evidence), not MEDIUM.")]
    [InlineData("""{"version":"t","discriminatingGroups":["DOCUMENT","STATED_BIRTH_DATE"]}""", "DiscriminatingGroups cannot hold STATED_BIRTH_DATE: what news states is supplementary and never concludes a MATCH.")]
    [InlineData("""{"version":"t","discriminatingGroups":[]}""", "DiscriminatingGroups must name at least one evidence group.")]
    [InlineData("""{"version":"t","discriminatingGroups":null}""", "DiscriminatingGroups must name at least one evidence group.")]
    [InlineData("""{"version":"t","discriminatingGroups":["DOCUMENT","NAME"]}""", "DiscriminatingGroups cannot hold NAME: the name, gender and nationality alone never conclude.")]
    [InlineData("""{"version":"t","facts":null}""", Families)]
    [InlineData("""{"version":"t","facts":[["GENDER","STATED_GENDER"]]}""", Families)]
    [InlineData("""{"version":"t","facts":[["NATIONALITY","DATE_OF_BIRTH"],["GENDER","STATED_GENDER"]]}""", Families)]
    [InlineData("""{"version":"t","facts":[["GENDER","STATED_GENDER"],["DATE_OF_BIRTH","STATED_AGE"]]}""", Families)]
    [InlineData("""{"version":"t","facts":[["GENDER","STATED_GENDER"],["DATE_OF_BIRTH","STATED_BIRTH_DATE","STATED_AGE","NATIONALITY"]]}""", Families)]
    [InlineData("""{"version":"t","facts":[["STATED_GENDER","GENDER"],["DATE_OF_BIRTH","STATED_BIRTH_DATE","STATED_AGE"]]}""", Families)]
    [InlineData("""{"version":"t","facts":[["GENDER","STATED_GENDER"],["GENDER","STATED_GENDER"]]}""", Families)]
    [InlineData("""{"version":"t","facts":[["GENDER","GENDER"],["DATE_OF_BIRTH","STATED_BIRTH_DATE","STATED_AGE"]]}""", Families)]
    [InlineData("""{"version":"t","severalDatesUBound":1}""", "SeveralDatesUBound must be in (0, 1), not 1.")]
    [InlineData("""{"version":"t","severalDatesUBound":0}""", "SeveralDatesUBound must be in (0, 1), not 0.")]
    [InlineData("""{"version":"t","nearNameEditDistance":-1}""", "NearNameEditDistance must be from 0 to 2, not -1.")]
    [InlineData("""{"version":"t","nearNameEditDistance":3}""", "NearNameEditDistance must be from 0 to 2, not 3.")]
    public void A_parameter_set_that_cannot_work_is_refused_with_what_is_wrong(string json, string message) => Assert.Equal(message, FileRefusal(json));

    [Theory]
    [InlineData("""{"version":"t","levels":{"NAME:FUZZY":{"m":0.5,"u":0.5}}}""", "'NAME:FUZZY' is not a Fellegi-Sunter level; the levels are NAME:EXACT, ", "")]
    [InlineData("""{"version":"t","threshold":1}""", NotASet, "")]
    [InlineData("""{"version":""", NotASet, "")]
    [InlineData("""{"version":"v","levels":[]}""", NotASet, "Path: $.levels")]
    [InlineData("""{"version":"v","matchSupportStrength":3}""", NotASet, "Path: $.matchSupportStrength")]
    [InlineData("""{"version":"v","matchSupportStrength":"HIGH, UNIQUE"}""", NotASet, "Path: $.matchSupportStrength")]
    [InlineData("""{"version":"v","noMatchBlockingSupport":"medium"}""", NotASet, "Path: $.noMatchBlockingSupport")]
    [InlineData("""{"version":"v","noMatchAtOrBelow":"NaN"}""", "NoMatchAtOrBelow must be a finite number, not NaN.", "")]
    [InlineData("""{"version":"v","discriminatingGroups":["PASSPORT"]}""", NotASet, "Path: $.discriminatingGroups[0]")]
    [InlineData("""{"version":"v","facts":[["GENDER","SEX"]]}""", NotASet, "Path: $.facts[0][1]")]
    public void An_unknown_level_or_a_wrong_shape_is_refused_naming_the_key(string json, string start, string names)
    {
        Assert.StartsWith(start, FileRefusal(json), StringComparison.Ordinal);
        Assert.Contains(names, FileRefusal(json), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("NAME:EXACT,GENDER:EXACT,NATIONALITY:EXACT,DATE_OF_BIRTH:DAY,DATE_OF_BIRTH:MONTH,DATE_OF_BIRTH:YEAR,DOCUMENT:AGREES,"
        + "STATED_GENDER:AGREES,STATED_AGE:AGREES,STATED_BIRTH_DATE:AGREES,OTHER_IDENTIFIER:SUPPORT_LOW", false, true)]
    [InlineData("NAME:NATIVE_CONFLICT,GENDER:DIFFERENT,NATIONALITY:DIFFERENT,DOCUMENT:DIFFERENT,STATED_GENDER:DIFFERENT,STATED_AGE:DIFFERENT,"
        + "STATED_BIRTH_DATE:DIFFERENT,TEMPORAL_ROLE:AGE_IMPLAUSIBLE", true, false)]
    [InlineData("NAME:PARTIAL_READING,NAME:PARTIAL_NEAR,NAME:PARTIAL_FAR,DATE_OF_BIRTH:WITHIN_TOLERANCE", false, false)]
    public void A_level_weighing_against_what_it_states_is_refused(string levels, bool above, bool below) => Assert.All(levels.Split(','), level =>
    {
        bool Refused(double m, double u) => Refusal(new() { Version = "t", Levels = Levels(level, m, u) })?.StartsWith($"Fellegi-Sunter level {level} states ", StringComparison.Ordinal) ?? false;
        Assert.Equal((above, false, below), (Refused(0.8, 0.1), Refused(0.5, 0.5), Refused(0.1, 0.8)));
    });

    [Theory]
    [InlineData(true, 0.9, 0.1, FarAboveNear + "m 0.1, u 0.8.")]
    [InlineData(true, 0.1, 0.8, null)]
    [InlineData(false, 0.9, 0.1, FarAboveNear + "NAME:PARTIAL_NEAR not given (weight 0).")]
    [InlineData(false, 0.5, 0.5, null)]
    public void A_far_name_weighing_above_the_near_name_is_refused(bool nearGiven, double m, double u, string? refusal)
    {
        var levels = Levels("NAME:PARTIAL_FAR", m, u);
        if (nearGiven) levels["NAME:PARTIAL_NEAR"] = new(0.1, 0.8);
        Assert.Equal(refusal, Refusal(new() { Version = "v", Levels = levels }));
    }

    public static TheoryData<FellegiSunterParameters, string> InCode()
    {
        var set = new FellegiSunterParameters { Version = "v", Levels = Levels("NAME:EXACT", 0.5, 0.1) };
        return new()
        {
            { set with { NoMatchAtOrBelow = double.NegativeInfinity }, "NoMatchAtOrBelow must be a finite number, not -Infinity." },
            { set with { MatchAtOrAbove = double.PositiveInfinity }, "MatchAtOrAbove must be a finite number, not Infinity." },
            { set with { InformativeNegativeWeight = double.NaN }, "InformativeNegativeWeight must be a finite number, not NaN." },
            { set with { Levels = Levels("NAME:EXACT", double.NaN, 0.1) }, "Fellegi-Sunter level NAME:EXACT: m and u must each be in (0, 1), not m NaN, u 0.1." },
            { set with { Levels = Levels("NAME:EXACT", 0.5, double.NaN) }, "Fellegi-Sunter level NAME:EXACT: m and u must each be in (0, 1), not m 0.5, u NaN." },
            { Set with { DiscriminatingGroups = [EvidenceGroup.Document, (EvidenceGroup)99] }, "DiscriminatingGroups: 99 is not an evidence group." },
            { set with { Levels = new Dictionary<string, FellegiSunterLevel>(), MatchAtOrAbove = 5 }, NoLevel },
        };
    }

    [Theory]
    [MemberData(nameof(InCode))]
    public void A_set_built_in_code_is_refused_as_a_file_is(FellegiSunterParameters set, string message) => Assert.Equal(message, Refusal(set));
}
