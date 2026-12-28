using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.SharedKernel.TextCleaning.TextFolding;
using static Aml.Core.SharedKernel.TextCleaning.TextSpacing;
using static Aml.Tests.CodePoints;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(TextFolding), typeof(TextSpacing))]
public class TextCleaningTests
{
    private static readonly Dictionary<string, Func<string, string>> Operations = new()
    {
        [nameof(ForReading)] = ForReading,
        [nameof(HalfWidthDigits)] = HalfWidthDigits,
        [nameof(HalfWidthAscii)] = HalfWidthAscii,
        [nameof(HalfWidthAsciiAndSpace)] = HalfWidthAsciiAndSpace,
        [nameof(Nfkc)] = Nfkc,
        [nameof(NfkcKeepingLength)] = s => NfkcKeepingLength(s),
        [nameof(Nfd)] = Nfd,
        [nameof(Nfc)] = Nfc,
        [nameof(RemoveWhiteSpace)] = RemoveWhiteSpace,
        [nameof(RemoveWhiteSpaceAndInformationSeparators)] = RemoveWhiteSpaceAndInformationSeparators,
        [nameof(CollapseWhiteSpace)] = CollapseWhiteSpace,
        [nameof(CollapseLineSpaces)] = CollapseLineSpaces,
        [nameof(CompactNotes)] = CompactNotes,
    };

    public static TheoryData<string> Names() => [.. Operations.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public void An_operation_keeps_an_empty_text_a_lone_surrogate_and_a_noncharacter(string operation)
    {
        Assert.Equal("", Operations[operation](""));
        Assert.All(["\uD800", "\uDFFF", "\U0000FDD0", "\U0000FFFF", "\U0010FFFF"], odd => Assert.Equal("a" + odd + "b", Operations[operation]("a" + odd + "b")));
    }

    [Theory]
    [InlineData(nameof(HalfWidthDigits), "{FF10}{FF19}", "09")]
    [InlineData(nameof(HalfWidthDigits), "{FF0F}{FF1A}", "{FF0F}{FF1A}")]
    [InlineData(nameof(HalfWidthDigits), "{FF21}{FF11}", "{FF21}1")]
    [InlineData(nameof(HalfWidthDigits), "{3000}", "{3000}")]
    [InlineData(nameof(HalfWidthDigits), "{20000}{FF15}", "{20000}5")]
    [InlineData(nameof(HalfWidthAscii), "{FF01}{FF5E}", "!~")]
    [InlineData(nameof(HalfWidthAscii), "{FF00}{FF5F}", "{FF00}{FF5F}")]
    [InlineData(nameof(HalfWidthAscii), "{3000}", "{3000}")]
    [InlineData(nameof(HalfWidthAsciiAndSpace), "{FF01}{FF5E}", "!~")]
    [InlineData(nameof(HalfWidthAsciiAndSpace), "{FF00}{FF5F}", "{FF00}{FF5F}")]
    [InlineData(nameof(HalfWidthAsciiAndSpace), "{3000}", " ")]
    [InlineData(nameof(HalfWidthAsciiAndSpace), "{00A0}", "{00A0}")]
    [InlineData(nameof(Nfkc), "Wang 王大明 A1", "Wang 王大明 A1")]
    [InlineData(nameof(Nfkc), "{3231}", "(株)")]
    [InlineData(nameof(Nfkc), "{FB01}{FFFF}{FB01}", "fi{FFFF}fi")]
    [InlineData(nameof(RemoveWhiteSpace), " a b\t\n{3000}{00A0}c{2028}", "abc")]
    [InlineData(nameof(RemoveWhiteSpace), "a{001C}b", "a{001C}b")]
    [InlineData(nameof(CollapseWhiteSpace), "  a \t\n b  ", "a b")]
    [InlineData(nameof(CollapseWhiteSpace), "a{3000}{3000}b", "a b")]
    [InlineData(nameof(CollapseWhiteSpace), "a{2028}{00A0}b", "a b")]
    [InlineData(nameof(CollapseWhiteSpace), "a{001C}b", "a{001C}b")]
    [InlineData(nameof(CollapseLineSpaces), " a\t\r\f\v b ", "a b")]
    [InlineData(nameof(CollapseLineSpaces), "a{00A0}{00A0}b", "a b")]
    [InlineData(nameof(CollapseLineSpaces), "a\nb", "a\nb")]
    [InlineData(nameof(CollapseLineSpaces), "a{3000}b", "a{3000}b")]
    [InlineData(nameof(CollapseLineSpaces), " {3000}a\n", "a")]
    [InlineData(nameof(CompactNotes), "  a  ", "a")]
    [InlineData(nameof(CompactNotes), "{0000}a", "a")]
    [InlineData(nameof(CompactNotes), "a \r b", "a b")]
    [InlineData(nameof(CompactNotes), "a {2028} b", "a\nb")]
    [InlineData(nameof(CompactNotes), "a\tb", "a b")]
    [InlineData(nameof(CompactNotes), "a {200B} b", "a b")]
    [InlineData(nameof(CompactNotes), "張{200B}文華", "張文華")]
    [InlineData(nameof(CompactNotes), "Cafe{0301} 葛{FE00}", "Cafe{0301} 葛{FE00}")]
    [InlineData(nameof(CompactNotes), "{FEFF}a{00AD}b{200E}", "ab")]
    [InlineData(nameof(CompactNotes), "a{2028}b{2029}c{000C}d{0085}e{000B}f", "a\nb\nc\nd\ne\nf")]
    [InlineData(nameof(CompactNotes), "19{E0020}50", "1950")]
    [InlineData(nameof(CompactNotes), "{20000} 葛{E0100}", "{20000} 葛{E0100}")]
    public void Each_operation_changes_what_its_name_says_and_nothing_else(string operation, string text, string expected) =>
        Assert.Equal(Chars(expected), Operations[operation](Chars(text)));

    [Theory]
    [InlineData("{FF21}{FF3A}{FF41}{FF5A}{FF10}{FF19}", "AZaz09")]
    [InlineData("{FF0C}{FF01}{FF1F}{FF1B}{FF08}{FF09}{3000}", "{FF0C}{FF01}{FF1F}{FF1B}{FF08}{FF09}{3000}")]
    [InlineData("{FF0D}{FF20}{FF3B}", "{FF0D}{FF20}{FF3B}")]
    [InlineData("{2460}{2473}", "{2460}{2473}")]
    [InlineData("{F900}", "{8C48}")]
    [InlineData("{FAD9}", "{9F8E}")]
    [InlineData("{FAFF}", "{FAFF}")]
    [InlineData("{F967}{8D77}{8A34}", "{4E0D}{8D77}{8A34}")]
    [InlineData("{FA11}", "{FA11}")]
    [InlineData("{FA6C}{FACF}{FAD0}{FAD1}{FAD5}{FAD6}{FAD7}", "{FA6C}{FACF}{FAD0}{FAD1}{FAD5}{FAD6}{FAD7}")]
    [InlineData("張文華 Chang", "張文華 Chang")]
    public void A_text_folded_for_reading_keeps_its_length_and_folds_once(string text, string expected)
    {
        var folded = ForReading(Chars(text));
        Assert.Equal((Chars(expected), Chars(text).Length), (folded, folded.Length));
        Assert.Equal(folded, ForReading(folded));
    }

    [Fact]
    public void Folding_goes_on_after_a_lone_surrogate() => Assert.Equal("A\uD800A", ForReading("Ａ\uD800Ａ"));

    [Theory]
    [InlineData("")]
    [InlineData("{FF0C}{FF1A}{FF1B}{FF1F}{FF01}{FF08}{FF09}{FF0D}{3000}")]
    public void For_reading_returns_the_same_string_when_it_holds_no_character_the_fold_may_change(string text)
    {
        var s = Chars(text);
        Assert.Same(s, ForReading(s));
        Assert.Same(s, HalfWidthDigits(s));
    }

    [Fact]
    public void For_reading_keeps_a_compatibility_ideograph_that_maps_to_itself() =>
        Assert.Equal(Chars("{FA0E}{FA0F}{FA11}{FA6C}"), ForReading(Chars("{FA0E}{FA0F}{FA11}{FA6C}")));

    [Theory]
    [InlineData("", true)]
    [InlineData("abc~{0000}{007F}", true)]
    [InlineData("{4DFF}", false)]
    [InlineData("{4E00}{9FFF}", true)]
    [InlineData("{A000}", false)]
    [InlineData("{00E9}", false)]
    public void Only_ascii_and_unified_ideographs_need_no_normalization(string text, bool expected) => Assert.Equal(expected, IsNormalizationInvariant(Chars(text)));

    [Theory]
    [InlineData("{FF21}{FF22}{FF11}", false, "AB1")]
    [InlineData("{3231}", false, "{3231}")]
    [InlineData("A01 B02", true, "a01 b02")]
    [InlineData("{20000}{FF21}01 {00C9}{0130}", true, "{20000}a01 {00C9}{0130}")]
    [InlineData("{1F14F}", true, "WC")]
    [InlineData("{1D400}", false, "{1D400}")]
    public void Nfkc_keeping_length_changes_only_what_keeps_the_offsets(string text, bool lower, string expected) => Assert.Equal(Chars(expected), NfkcKeepingLength(Chars(text), lower));

    [Theory]
    [InlineData("{00E9}", "e{0301}")]
    [InlineData("{30B4}", "{30B3}{3099}")]
    public void Canonical_forms_are_each_others_inverse(string composed, string decomposed) =>
        Assert.Equal((Chars(decomposed), Chars(composed)), (Nfd(Chars(composed)), Nfc(Chars(decomposed))));

    [Theory]
    [InlineData("", "", new int[0])]
    [InlineData("a b", "ab", new[] { 0, 2 })]
    [InlineData(" {001D}x{001F}", "x", new[] { 2 })]
    [InlineData("a{001B}b", "a{001B}b", new[] { 0, 1, 2 })]
    [InlineData("{20000} b", "{20000}b", new[] { 0, 1, 3 })]
    public void White_space_and_information_separators_are_removed_with_the_offsets_left(string text, string expected, int[] offsets)
    {
        Assert.Equal(Chars(expected), RemoveWhiteSpaceAndInformationSeparators(Chars(text)));
        var (compact, at) = RemoveWhiteSpaceAndInformationSeparatorsWithOffsets(Chars(text));
        Assert.Equal(Chars(expected), compact);
        Assert.Equal(offsets, at);
    }
}
