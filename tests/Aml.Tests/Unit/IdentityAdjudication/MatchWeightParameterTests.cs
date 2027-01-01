using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.SharedKernel;
using Aml.Infra.IdentityAdjudication.MatchWeights;
using static Aml.Core.SharedKernel.EvidenceGroup;
using static Aml.Tests.MatchWeightInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(FellegiSunterParameters), Rule = "match-weight-rules.md#safe-bounds-of-the-parameter-set")]
public class MatchWeightParameterTests
{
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
            MinimumNegativeGroups = 3,
            InformativeNegativeWeight = -2,
            MatchSupportStrength = Strength.Unique,
            DiscriminatingGroups = [EvidenceGroup.IdentityDocument, DateOfBirth],
        };
        Assert.All([Set, everyField, FellegiSunterParameters.Default], set => Assert.Equal(set.ToJson(), FellegiSunterParameters.FromJson(set.ToJson()).ToJson()));
        Assert.Contains("\"matchSupportStrength\": \"UNIQUE\"", everyField.ToJson(), StringComparison.Ordinal);
        Assert.Contains("\"DATE_OF_BIRTH\"", everyField.ToJson(), StringComparison.Ordinal);
    }

    public static TheoryData<string, FellegiSunterParameters> PartialFiles()
    {
        var code = FellegiSunterParameters.Default with { Version = "bank" };
        return new()
        {
            { """{"version":"bank"}""", code },
            { """{"version":"bank","minimumNegativeGroups":3,"noMatchAtOrBelow":-8}""", code with { MinimumNegativeGroups = 3, NoMatchAtOrBelow = -8 } },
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

    [Theory]
    [InlineData("""{"version":"v","levels":{},"matchAtOrAbove":-1e9999}""")]
    [InlineData("""{"version":"v","levels":{"NAME:EXACT":{"m":0.5,"u":1e-9999}}}""")]
    public void A_file_with_a_number_that_is_not_finite_is_refused(string json) => Assert.NotEmpty(FileRefusal(json));

    [Theory]
    [InlineData("""{"levels":{}}""", "The Fellegi-Sunter parameter set has no version.")]
    [InlineData("""{"version":"t","levels":{}}""", NoLevel)]
    [InlineData("""{"version":"t","levels":{},"noMatchAtOrBelow":-5,"matchAtOrAbove":null}""", NoLevel)]
    [InlineData("""{"version":"t","levels":{"NAME:EXACT":{"m":1,"u":0.5}}}""", "Fellegi-Sunter level NAME:EXACT: m and u must each be in (0, 1), not m 1, u 0.5.")]
    [InlineData("""{"version":"t","levels":{"NAME:EXACT":{"m":0.5,"u":0}}}""", "Fellegi-Sunter level NAME:EXACT: m and u must each be in (0, 1), not m 0.5, u 0.")]
    [InlineData("""{"version":"t","levels":{"IDENTITY_DOCUMENT:DIFFERENT":{"m":0.8,"u":0.1}}}""",
        "Fellegi-Sunter level IDENTITY_DOCUMENT:DIFFERENT states a difference and may not weigh toward a match (m above u), not m 0.8, u 0.1.")]
    [InlineData("""{"version":"fs-review","noMatchAtOrBelow":-5,"levels":{"NAME:PARTIAL_FAR":{"m":0.1,"u":0.8},"NATIONALITY:DIFFERENT":{"m":0.1,"u":0.8},"IDENTITY_DOCUMENT:DIFFERENT":{"m":0.8,"u":0.1}}}""",
        "Fellegi-Sunter level IDENTITY_DOCUMENT:DIFFERENT states a difference and may not weigh toward a match (m above u), not m 0.8, u 0.1.")]
    [InlineData("""{"version":"t","noMatchAtOrBelow":0}""", "NoMatchAtOrBelow must be below 0 (a NO_MATCH needs weight against), not 0.")]
    [InlineData("""{"version":"t","matchAtOrAbove":0}""", "MatchAtOrAbove must be above 0 (a MATCH needs weight for), not 0.")]
    [InlineData("""{"version":"t","minimumNegativeGroups":1}""", "MinimumNegativeGroups must be at least 2 (the name alone never concludes), not 1.")]
    [InlineData("""{"version":"t","informativeNegativeWeight":0}""", "InformativeNegativeWeight must be below 0, not 0.")]
    [InlineData("null", "Not a Fellegi-Sunter parameter set: the file is empty.")]
    [InlineData("""{"version":"v","levels":null}""", "The Fellegi-Sunter parameter set has no levels: 'levels' is null; give an object of GROUP:LEVEL to { m, u }.")]
    [InlineData("""{"version":"v","levels":{"NAME:EXACT":null}}""", "Fellegi-Sunter level NAME:EXACT is null; give { \"m\": ..., \"u\": ... }.")]
    [InlineData("""{"version":"t","matchSupportStrength":"MEDIUM"}""", "MatchSupportStrength must be HIGH or UNIQUE (a MATCH needs direct evidence), not MEDIUM.")]
    [InlineData("""{"version":"t","discriminatingGroups":["IDENTITY_DOCUMENT","STATED_BIRTH_DATE"]}""", "DiscriminatingGroups cannot hold STATED_BIRTH_DATE: what news states is supplementary and never concludes a MATCH.")]
    [InlineData("""{"version":"t","discriminatingGroups":[]}""", "DiscriminatingGroups must name at least one evidence group.")]
    [InlineData("""{"version":"t","discriminatingGroups":null}""", "DiscriminatingGroups must name at least one evidence group.")]
    [InlineData("""{"version":"t","discriminatingGroups":["IDENTITY_DOCUMENT","NAME"]}""", "DiscriminatingGroups cannot hold NAME: the name, gender and nationality alone never conclude.")]
    public void A_parameter_set_that_cannot_work_is_refused_with_what_is_wrong(string json, string message) => Assert.Equal(message, FileRefusal(json));

    [Theory]
    [InlineData("""{"version":"t","levels":{"NAME:FUZZY":{"m":0.5,"u":0.5}}}""", "'NAME:FUZZY' is not a Fellegi-Sunter level; the levels are NAME:EXACT, ", "")]
    [InlineData("""{"version":"t","threshold":1}""", NotASet, "")]
    [InlineData("""{"version":""", NotASet, "")]
    [InlineData("""{"version":"v","levels":[]}""", NotASet, "Path: $.levels")]
    [InlineData("""{"version":"v","matchSupportStrength":3}""", NotASet, "Path: $.matchSupportStrength")]
    [InlineData("""{"version":"v","matchSupportStrength":"HIGH, UNIQUE"}""", NotASet, "Path: $.matchSupportStrength")]
    [InlineData("""{"version":"v","matchSupportStrength":"high"}""", NotASet, "Path: $.matchSupportStrength")]
    [InlineData("""{"version":"v","noMatchAtOrBelow":"NaN"}""", "NoMatchAtOrBelow must be a finite number, not NaN.", "")]
    [InlineData("""{"version":"v","discriminatingGroups":["PASSPORT"]}""", NotASet, "Path: $.discriminatingGroups[0]")]
    public void An_unknown_level_or_a_wrong_shape_is_refused_naming_the_key(string json, string start, string names)
    {
        Assert.StartsWith(start, FileRefusal(json), StringComparison.Ordinal);
        Assert.Contains(names, FileRefusal(json), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("NAME:EXACT,GENDER:EXACT,NATIONALITY:EXACT,DATE_OF_BIRTH:DAY,DATE_OF_BIRTH:MONTH,DATE_OF_BIRTH:YEAR,IDENTITY_DOCUMENT:AGREES,"
        + "STATED_GENDER:AGREES,STATED_AGE:AGREES,STATED_BIRTH_DATE:AGREES,OTHER_IDENTIFIER:SUPPORT_LOW", false, true)]
    [InlineData("NAME:NATIVE_CONFLICT,GENDER:DIFFERENT,NATIONALITY:DIFFERENT,IDENTITY_DOCUMENT:DIFFERENT,STATED_GENDER:DIFFERENT,STATED_AGE:DIFFERENT,"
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
            { Set with { DiscriminatingGroups = [EvidenceGroup.IdentityDocument, (EvidenceGroup)99] }, "DiscriminatingGroups: 99 is not an evidence group." },
            { set with { Levels = new Dictionary<string, FellegiSunterLevel>(), MatchAtOrAbove = 5 }, NoLevel },
        };
    }

    [Theory]
    [MemberData(nameof(InCode))]
    public void A_set_built_in_code_is_refused_as_a_file_is(FellegiSunterParameters set, string message) => Assert.Equal(message, Refusal(set));
}
