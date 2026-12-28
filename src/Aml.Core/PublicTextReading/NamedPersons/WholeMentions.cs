using System.Globalization;
using System.Text;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.NamedPersons;

internal static class WholeMentions
{
    internal static bool IsWholeMention(string text, int start, int end) => IsWholeOnLeft(text, start) && IsWholeOnRight(text, end);

    internal const string QuotationMarks = "「」『』“”\"＂";

    private const string Boundaries = ",.;:!?()[]{}，。、；：！？（）［］【】〔〕｛｝" + QuotationMarks;

    internal static bool IsWholeOnRight(string text, int end)
    {
        Rune next = default;
        while (end < text.Length && IsSkippedFirst(text.AsSpan(end), out next, out var used)) end += used;
        if (end >= text.Length) return true;
        if (!IsNameCharacter(next)) return IsBoundary(next);
        return SafeFollowers.Any(f => text.AsSpan(end).StartsWith(f, StringComparison.Ordinal));
    }

    internal static bool IsWholeOnLeft(string text, int start)
    {
        var before = text.AsSpan(0, start);
        Rune previous = default;
        while (!before.IsEmpty && IsSkippedLast(before, out previous, out var used)) before = before[..^used];
        if (before.IsEmpty) return true;
        if (!IsNameCharacter(previous)) return IsBoundary(previous);
        if (start < text.Length && TextCharacters.IsCjk(text[start]) && previous.IsAscii) return true;
        return SentenceText.EndsWithAny(before, NewsRoles.Roles) || SentenceText.EndsWithAny(before, SafePreceders);
    }

    private static bool IsSkippedFirst(ReadOnlySpan<char> text, out Rune first, out int used)
    {
        Rune.DecodeFromUtf16(text, out first, out used);
        return IsSkipped(first);
    }

    private static bool IsSkippedLast(ReadOnlySpan<char> text, out Rune last, out int used)
    {
        Rune.DecodeLastFromUtf16(text, out last, out used);
        return IsSkipped(last);
    }

    private static bool IsSkipped(Rune r) => Rune.GetUnicodeCategory(r) == UnicodeCategory.Format || IsVariationSelector(r);

    private static bool IsVariationSelector(Rune r) => r.Value is >= 0xFE00 and <= 0xFE0F or >= 0xE0100 and <= 0xE01EF;

    private static bool IsBoundary(Rune r) => Rune.IsWhiteSpace(r) || (r.IsBmp && Boundaries.Contains((char)r.Value, StringComparison.Ordinal));

    private static bool IsNameCharacter(Rune r) => Rune.IsLetterOrDigit(r) || Rune.GetUnicodeCategory(r) == UnicodeCategory.PrivateUse;

    internal static readonly string[] SafePreceders =
    [
        "據了解", "據報", "據悉", "主嫌", "偵辦", "審理", "搜索", "與", "及", "跟", "的", "是", "對", "將", "被", "把", "給", "稱", "指", "即", "而", "並", "且",
    ];

    internal static readonly string[] SafeFollowers =
    [
        "涉", "遭", "被", "與", "及", "等", "因", "已", "則", "也", "亦", "稱", "說", "並", "坦", "供", "否", "辯", "均", "獲", "未", "不", "的",
        "詐欺", "貪污", "違反", "侵占", "背信", "洗錢", "竊盜", "偽造", "有期徒刑", "無期徒刑", "拘役", "罰金", "死刑",
    ];
}
