using Aml.Core.PublicTextReading.NamedPersons;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>Whether a mention is a whole name on each side (identity-adjudication.md#age-stated-in-a-source).</summary>
[Unit(typeof(WholeMentions))]
public class WholeMentionsTests
{
    [Theory]
    [InlineData("張文華", 3, true)]            // the end of the text
    [InlineData("25歲的張文華遭起訴", 7, true)]  // a particle that never starts a name
    [InlineData("25歲的張文華，", 7, true)]
    [InlineData("25歲的張文華明遭起訴", 7, false)] // a longer name
    public void A_whole_mention_ends_at_punctuation_the_end_or_a_safe_follower(string text, int end, bool whole) =>
        Assert.Equal(whole, WholeMentions.IsWholeOnRight(text, end));

    // On the left: the start, punctuation, a role word or a safe preceder; another ideograph may begin a longer name.
    // Text with the name 張文華 at the marked place (SUP: a supplementary ideograph U+21619, VS: U+FE00) → whole on the left.
    [Theory]
    [InlineData("張文華（30歲）", true)]             // the start of the text
    [InlineData("報導，張文華（30歲）", true)]         // after punctuation
    [InlineData("被告張文華（30歲）", true)]           // after a role word
    [InlineData("主嫌張文華（30歲）", true)]
    [InlineData("與張文華（30歲）", true)]             // after a safe preceder
    [InlineData("據報張文華（30歲）", true)]
    [InlineData("A張文華（30歲）", true)]              // a Latin letter before an ideograph name
    [InlineData("歐陽張文華（30歲）", false)]          // another ideograph: may be a longer name
    [InlineData("SUP張文華（30歲）", false)]
    [InlineData("歐VS張文華（30歲）", false)]           // a variation selector is skipped: 歐 decides
    [InlineData("和張文華（30歲）", false)]            // 和 is also a surname: not a safe preceder
    public void A_whole_mention_starts_at_the_start_punctuation_a_role_word_or_a_safe_preceder(string text, bool whole)
    {
        text = text.Replace("SUP", char.ConvertFromUtf32(0x21619), StringComparison.Ordinal).Replace("VS", char.ConvertFromUtf32(0xFE00), StringComparison.Ordinal);
        Assert.Equal(whole, WholeMentions.IsWholeOnLeft(text, text.IndexOf("張文華", StringComparison.Ordinal)));
    }
}
