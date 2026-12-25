using Aml.Core.PublicTextReading.NamedPersons;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(WholeMentions))]
public class WholeMentionsTests
{
    [Theory]
    [InlineData("張文華", 3, true)]
    [InlineData("25歲的張文華遭起訴", 7, true)]
    [InlineData("25歲的張文華，", 7, true)]
    [InlineData("25歲的張文華明遭起訴", 7, false)]
    public void A_whole_mention_ends_at_punctuation_the_end_or_a_safe_follower(string text, int end, bool whole) =>
        Assert.Equal(whole, WholeMentions.IsWholeOnRight(text, end));

    [Theory]
    [InlineData("張文華（30歲）", true)]
    [InlineData("報導，張文華（30歲）", true)]
    [InlineData("被告張文華（30歲）", true)]
    [InlineData("主嫌張文華（30歲）", true)]
    [InlineData("與張文華（30歲）", true)]
    [InlineData("據報張文華（30歲）", true)]
    [InlineData("A張文華（30歲）", true)]
    [InlineData("歐陽張文華（30歲）", false)]
    [InlineData("SUP張文華（30歲）", false)]
    [InlineData("歐VS張文華（30歲）", false)]
    [InlineData("和張文華（30歲）", false)]
    public void A_whole_mention_starts_at_the_start_punctuation_a_role_word_or_a_safe_preceder(string text, bool whole)
    {
        text = text.Replace("SUP", char.ConvertFromUtf32(0x21619), StringComparison.Ordinal).Replace("VS", char.ConvertFromUtf32(0xFE00), StringComparison.Ordinal);
        Assert.Equal(whole, WholeMentions.IsWholeOnLeft(text, text.IndexOf("張文華", StringComparison.Ordinal)));
    }
}
