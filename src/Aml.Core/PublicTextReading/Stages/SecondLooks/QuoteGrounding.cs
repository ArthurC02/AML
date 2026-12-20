using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

/// <summary>Whether a model's quote is in the text: every part split at an ellipsis, and for a yes one part near a name.</summary>
internal static partial class QuoteGrounding
{
    internal static bool Grounded(string quote, string text, IReadOnlyList<string>? names = null)
    {
        var parts = Parts(quote);
        if (parts.Length < 2) parts = [quote];
        var keys = parts.Select(Compact).ToArray();
        if (keys.Any(k => k.Length == 0)) return false;
        if (names is null)
        {
            var content = Compact(text);
            return keys.All(k => content.Contains(k, StringComparison.Ordinal));
        }

        // Every part is in the text, and one of them near a name.
        var (compact, offsets) = TextSpacing.RemoveWhiteSpaceAndInformationSeparatorsWithOffsets(TextFolding.ForReading(text));
        var matches = Array.ConvertAll(keys, k => compact.IndexOf(k, StringComparison.Ordinal));
        return Array.IndexOf(matches, -1) < 0
            && Enumerable.Range(0, keys.Length).Any(i => NearName(text, offsets[matches[i]], offsets[matches[i] + keys[i].Length - 1], names));
    }

    private static bool NearName(string text, int start, int end, IReadOnlyList<string> names)
    {
        int Left(int i)
        {
            while (i > 0 && !IsPassageEnd(text[i - 1])) i--;
            return i;
        }
        int Right(int i)
        {
            while (i < text.Length - 1 && !IsPassageEnd(text[i])) i++;
            return i;
        }
        var left = Left(start);
        var right = Right(end);
        if (left > 0) left = Left(left - 1);
        if (right < text.Length - 1) right = Right(right + 1);
        var span = Compact(text[left..(right + 1)]);
        return names.Any(n => span.Contains(Compact(n), StringComparison.Ordinal));
    }

    internal static string[] Parts(string quote) => [.. Ellipsis().Split(quote).Where(p => p.Any(c => !TextCharacters.IsWhiteSpaceOrInformationSeparator(c)))];

    // A quote and the text it is grounded in are compared through the reading fold: a model may quote either form.
    internal static string Compact(string s) => TextSpacing.RemoveWhiteSpaceAndInformationSeparators(TextFolding.ForReading(s));

    private static bool IsPassageEnd(char c) => TextCharacters.IsSentenceOrLineEnd(c) || c == '…';

    [GeneratedRegex(@"(?:\.{3}|…|⋯)")]
    private static partial Regex Ellipsis();
}
