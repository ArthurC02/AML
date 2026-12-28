using Aml.Core.SharedKernel.Normalization;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(CountryCode))]
public class CountryCodeTests
{
    [Fact]
    public void An_alpha_2_code_is_one_country_written_as_its_code()
    {
        Assert.Same(CountryCode.Taiwan, CountryCode.Of("TW"));
        Assert.Equal("JP", CountryCode.Of("JP")!.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("XX")]
    [InlineData("tw")]
    [InlineData("TWN")]
    [InlineData("Taiwan")]
    public void Any_other_text_is_no_country_code(string text) => Assert.Null(CountryCode.Of(text));
}
