using System.Globalization;
using System.Text;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading.NamedPersons;

/// <summary>Whether a name's mention is whole on each side: identity-adjudication.md#age-stated-in-a-source.</summary>
internal static class WholeMentions
{
    internal static bool IsWholeMention(string text, int start, int end) => IsWholeOnLeft(text, start) && IsWholeOnRight(text, end);

    internal const string QuotationMarks = "「」『』“”\"＂";

    // Beside a non-name character only white space or these bound a name; an apostrophe-like mark, hyphen or symbol may continue it.
    private const string Boundaries = ",.;:!?()[]{}，。、；：！？（）［］【】〔〕｛｝" + QuotationMarks;

    /// <summary>A private-use (造字) character continues a name; format characters and variation selectors are skipped.</summary>
    internal static bool IsWholeOnRight(string text, int end)
    {
        Rune next = default;
        var used = 0;
        while (end < text.Length && IsSkippedFirst(text.AsSpan(end), out next, out used)) end += used;
        if (end >= text.Length) return true;
        if (!IsNameCharacter(next)) return IsBoundary(next);
        return SafeFollowers.Any(f => text.AsSpan(end).StartsWith(f, StringComparison.Ordinal));
    }

    /// <summary>As <see cref="IsWholeOnRight"/>; a role word of the news digest (被告張文華) also ends what comes before.</summary>
    internal static bool IsWholeOnLeft(string text, int start)
    {
        var before = text.AsSpan(0, start);
        Rune previous = default;
        var used = 0;
        while (!before.IsEmpty && IsSkippedLast(before, out previous, out used)) before = before[..^used];
        if (before.IsEmpty) return true;
        if (!IsNameCharacter(previous)) return IsBoundary(previous);
        if (start < text.Length && CjkText.IsCjk(text[start]) && previous.IsAscii) return true;
        return NewsRoles.EndsWithRoleWord(before) || SentenceText.EndsWithAny(before, SafePreceders);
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

    /// <summary>Surnames (和, 向) and given-name ends (為) left out; incomplete costs a REVIEW, never a conclusion.</summary>
    internal static readonly string[] SafePreceders =
    [
        "據了解", "據報", "據悉", "主嫌", "偵辦", "審理", "搜索", "與", "及", "跟", "的", "是", "對", "將", "被", "把", "給", "稱", "指", "即", "而", "並", "且",
    ];

    /// <summary>Particles that never start a name or an organisation, and a court text's offence and penalty words; closed.</summary>
    internal static readonly string[] SafeFollowers =
    [
        "涉", "遭", "被", "與", "及", "等", "因", "已", "則", "也", "亦", "稱", "說", "並", "坦", "供", "否", "辯", "均", "獲", "未", "不", "的",
        "詐欺", "貪污", "違反", "侵占", "背信", "洗錢", "竊盜", "偽造", "有期徒刑", "無期徒刑", "拘役", "罰金", "死刑",
    ];
}
