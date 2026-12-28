using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(Romanization))]
public class RomanizationTests
{
    [Fact]
    public void Reading_keys_meet_across_scripts()
    {
        var han = Romanization.ReadingKeys("陳水扁");
        Assert.Contains("CHENSHUIBIAN", han);
        Assert.Contains("CHENSHUIBIAN", Romanization.ReadingKeys("Chen Shui-bian"));
        Assert.NotEmpty(han.Intersect(Romanization.ReadingKeys("Shui-bian Chen")));
        Assert.Contains("ZENGGUOFAN", Romanization.ReadingKeys("曾國藩"));
    }

    [Theory]
    [InlineData("黃?明")]
    [InlineData("Smith-Jones")]
    public void A_name_with_an_unknown_character_or_syllable_has_none(string name) => Assert.Empty(Romanization.ReadingKeys(name));

    [Theory]
    [InlineData("那哪咯")]
    [InlineData("那哪呵欸")]
    [InlineData("單單單單單")]
    public void A_chinese_name_keeps_at_most_64_reading_keys(string name)
    {
        var read = Romanization.ReadingKeys(name);
        Assert.InRange(read.Count, 1, Romanization.MaxReadingKeys);
        if (name.StartsWith('那')) Assert.Equal((64, 64), (read.Count, read.Distinct().Count()));
    }
}
