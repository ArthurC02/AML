using System.Reflection;
using System.Text.Json;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Integration.SharedKernel;

/// <summary>Every Core enum's codes, swept by reflection, equal the names the JSON naming policy gives.</summary>
[Integration(typeof(EnumCodes))]
public class EnumCodesSweepTests
{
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

    private static readonly MethodInfo CodeOf = typeof(EnumCodes).GetMethod(nameof(EnumCodes.Code))!;
}
