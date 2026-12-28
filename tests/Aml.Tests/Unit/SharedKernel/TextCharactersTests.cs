using System.Text;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.SharedKernel.TextCleaning.TextCharacters;
using static Aml.Tests.CodePoints;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(TextCharacters))]
public class TextCharactersTests
{
    private static Func<Rune, bool> Basic(Func<char, bool> holds) => r => r.IsBmp && holds((char)r.Value);

    private static readonly Dictionary<string, Func<Rune, bool>> Classes = new()
    {
        [nameof(IsFullWidthDigit)] = Basic(IsFullWidthDigit),
        [nameof(IsNoncharacter)] = IsNoncharacter,
        [nameof(IsDecimalDigit)] = IsDecimalDigit,
        [nameof(IsCjk)] = Basic(IsCjk),
        [nameof(IsCjkUnified)] = Basic(IsCjkUnified),
        [nameof(IsHanIdeograph)] = IsHanIdeograph,
        [nameof(IsCjkOrSupplementaryIdeograph)] = IsCjkOrSupplementaryIdeograph,
        [nameof(IsNameTermIdeograph)] = IsNameTermIdeograph,
        [nameof(IsWhiteSpaceOrInformationSeparator)] = Basic(IsWhiteSpaceOrInformationSeparator),
        [nameof(IsNotesBlank)] = IsNotesBlank,
        [nameof(IsLineBreak)] = Basic(IsLineBreak),
        [nameof(IsCjkSentenceEnd)] = Basic(IsCjkSentenceEnd),
        [nameof(IsSentenceEnd)] = Basic(IsSentenceEnd),
        [nameof(IsSentenceOrLineEnd)] = Basic(IsSentenceOrLineEnd),
        [nameof(IsMaskSymbol)] = Basic(IsMaskSymbol),
        [nameof(IsMaskedFormMask)] = Basic(IsMaskedFormMask),
        [nameof(IsHiddenNameMask)] = Basic(IsHiddenNameMask),
        [nameof(IsLetterMask)] = Basic(IsLetterMask),
        [nameof(IsUnrenderable)] = IsUnrenderable,
        [nameof(IsNameSeparator)] = Basic(IsNameSeparator),
    };

    [Theory]
    [InlineData(nameof(IsFullWidthDigit), "FF10 FF19", "FF0F FF1A")]
    [InlineData(nameof(IsNoncharacter), "FDD0 FDEF FFFE FFFF 10FFFF", "FDCF FDF0 FFFD 20000")]
    [InlineData(nameof(IsDecimalDigit), "1D7DD", "3007")]
    [InlineData(nameof(IsCjk), "3400 9FFF", "33FF A000")]
    [InlineData(nameof(IsCjkUnified), "4E00 9FFF", "4DFF A000")]
    [InlineData(nameof(IsHanIdeograph), "3400 4DBF 4E00 9FFF F900 FAFF 20000 3FFFF", "33FF 4DC0 4DFF A000 F8FF FB00 1FFFF 40000")]
    [InlineData(nameof(IsCjkOrSupplementaryIdeograph), "4DC0 20000 3FFFF", "F900 1FFFF 40000")]
    [InlineData(nameof(IsNameTermIdeograph), "3400 9FFF E000 FAFF 20000 323AF", "33FF A000 D7FF FB00 1FFFF 323B0")]
    [InlineData(nameof(IsWhiteSpaceOrInformationSeparator), "1C 1F 3000", "1B")]
    [InlineData(nameof(IsNotesBlank), "7F 3000", "200B")]
    [InlineData(nameof(IsLineBreak), "0A 0B 0C 0D 85 2028 2029", "09 0E")]
    [InlineData(nameof(IsCjkSentenceEnd), "3002 FF01 FF1F FF1B", "21 FF0C")]
    [InlineData(nameof(IsSentenceEnd), "3002 21 3F 3B", "2E 0A")]
    [InlineData(nameof(IsSentenceOrLineEnd), "0A 3B", "0D")]
    [InlineData(nameof(IsMaskSymbol), "25CB 3007 25EF 25CF D7", "4F")]
    [InlineData(nameof(IsMaskedFormMask), "25CB FF2F 4F", "6F FF0A")]
    [InlineData(nameof(IsHiddenNameMask), "4F FF0A 2A FF38 58", "78 3F")]
    [InlineData(nameof(IsLetterMask), "4F 6F 58 78", "FF2F 51")]
    [InlineData(nameof(IsUnrenderable), "3F 2A FFFD", "FF1F 25CB")]
    [InlineData(nameof(IsNameSeparator), "20 3000 B7 2027 30FB FF65", "FF0E 2D")]
    public void Each_class_holds_its_code_points_and_not_the_ones_beside_them(string member, string inside, string outside)
    {
        Assert.All(Runes(inside), r => Assert.True(Classes[member](r)));
        Assert.All(Runes(outside), r => Assert.False(Classes[member](r)));
    }

    [Theory]
    [InlineData("3{0665}", 0, 1, true)]
    [InlineData("{0665}3", 1, 1, true)]
    [InlineData("3{1D7DD}", 0, 1, true)]
    [InlineData("{1D7DD}3", 2, 1, true)]
    [InlineData("a3b", 1, 1, false)]
    [InlineData("3, 5", 0, 1, false)]
    [InlineData("3", 0, 1, false)]
    public void Touching_a_decimal_digit(string text, int index, int length, bool expected) => Assert.Equal(expected, TouchesDecimalDigit(Chars(text), index, length));

    [Theory]
    [InlineData("abc", 0, "")]
    [InlineData("abc", -1, "")]
    [InlineData("abc", 3, "abc")]
    [InlineData("abc", 2, "ab")]
    [InlineData("a{20000}b", 2, "a")]
    [InlineData("a{20000}b", 3, "a{20000}")]
    public void The_head_of_a_text_never_ends_inside_a_character(string s, int max, string expected) => Assert.Equal(Chars(expected), Head(Chars(s), max));
}
