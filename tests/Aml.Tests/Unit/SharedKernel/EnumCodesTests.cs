using System.Text.Json;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(EnumCodes))]
public class EnumCodesTests
{
    [Theory]
    [InlineData(Shape.ABCDef, "ABC_DEF")]
    [InlineData(Shape.Level2Check, "LEVEL2_CHECK")]
    [InlineData(Shape.A2B, "A2_B")]
    [InlineData(Shape.Already_Snake, "ALREADY_SNAKE")]
    [InlineData(Shape.X, "X")]
    public void Word_starts_follow_the_naming_policy(Shape value, string code) =>
        Assert.Equal((code, code), (EnumCodes.Code(value), JsonNamingPolicy.SnakeCaseUpper.ConvertName(value.ToString())));

    public enum Shape { ABCDef, Level2Check, A2B, Already_Snake, X }
}
