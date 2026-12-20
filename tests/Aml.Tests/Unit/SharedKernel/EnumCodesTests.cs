using System.Reflection;
using System.Text.Json;
using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.SharedKernel;

/// <summary>A code is its enum name in SNAKE_CASE_UPPER, as stored and as the wire's enum converter writes it.</summary>
[Unit(typeof(EnumCodes))]
public class EnumCodesTests
{
    [Theory]
    [InlineData(EvidenceGroup.DateOfBirth, "DATE_OF_BIRTH")]
    [InlineData(EvidenceGroup.Name, "NAME")]
    [InlineData(ComparisonStatus.SubjectMissing, "SUBJECT_MISSING")]
    [InlineData(Strength.Medium, "MEDIUM")]
    [InlineData(IdentityDecision.NoMatch, "NO_MATCH")]
    public void A_code_is_the_name_in_upper_snake_case(Enum value, string code) =>
        Assert.Equal(code, (string)CodeOf.MakeGenericMethod(value.GetType()).Invoke(null, [value])!);

    // The JSON enum converter (AmlJson) writes the same names: a stored code and a written enum never differ.
    [Fact]
    public void Every_member_of_every_core_enum_has_the_code_the_json_naming_policy_gives()
    {
        var enums = typeof(EnumCodes).Assembly.GetTypes().Where(t => t.IsEnum).ToList();
        var differ = enums.SelectMany(t => Enum.GetValues(t).Cast<Enum>())
            .Where(v => (string)CodeOf.MakeGenericMethod(v.GetType()).Invoke(null, [v])! != JsonNamingPolicy.SnakeCaseUpper.ConvertName(v.ToString()))
            .Select(v => $"{v.GetType().Name}.{v}");
        Assert.NotEmpty(enums);
        Assert.Empty(differ);
    }

    // Shapes no Core enum has yet: a run of capitals, a digit, an underscore.
    [Theory]
    [InlineData(Shape.ABCDef, "ABC_DEF")]
    [InlineData(Shape.Level2Check, "LEVEL2_CHECK")]
    [InlineData(Shape.A2B, "A2_B")]
    [InlineData(Shape.Already_Snake, "ALREADY_SNAKE")]
    [InlineData(Shape.X, "X")]
    public void Word_starts_follow_the_naming_policy(Shape value, string code) =>
        Assert.Equal((code, code), (EnumCodes.Code(value), JsonNamingPolicy.SnakeCaseUpper.ConvertName(value.ToString())));

    public enum Shape { ABCDef, Level2Check, A2B, Already_Snake, X }

    private static readonly MethodInfo CodeOf = typeof(EnumCodes).GetMethod(nameof(EnumCodes.Code))!;
}
