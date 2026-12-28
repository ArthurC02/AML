using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.PartiesAndLists;

[Unit(typeof(StatedCountries))]
public class StatedCountriesTests
{
    [Theory]
    [InlineData("TW", "TW", true)]
    [InlineData("HK|TW", "HK,TW", true)]
    [InlineData("", "", true)]
    [InlineData("-", "", true)]
    [InlineData("ZZ", "", false)]
    [InlineData("tw", "", false)]
    [InlineData("HK / Atlantis", "HK", false)]
    public void Only_a_real_country_is_read(string values, string codes, bool readWhole)
    {
        var stated = new StatedCountries(values.Split('|', StringSplitOptions.RemoveEmptyEntries), [], "國籍");
        Assert.Equal((codes, readWhole), (string.Join(',', stated.Codes), stated.ReadWhole));
    }

    [Theory]
    [InlineData("AMBIGUOUS:國籍 2", false)]
    [InlineData("AMBIGUOUS:Citizenship", true)]
    [InlineData("PLACEHOLDER_TEXT:國籍", true)]
    public void A_finding_of_the_field_says_a_value_was_not_read(string finding, bool readWhole) =>
        Assert.Equal(readWhole, new StatedCountries(["US"], [Finding.Parse(finding)], "國籍").ReadWhole);
}
