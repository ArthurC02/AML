using System.Reflection;
using System.Text.Json;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Integration.SharedKernel;

[Integration(typeof(EnumCodes))]
public class EnumCodesSweepTests
{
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
