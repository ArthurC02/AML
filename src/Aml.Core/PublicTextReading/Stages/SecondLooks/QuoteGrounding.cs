using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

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

        var (compact, offsets) = TextSpacing.RemoveWhiteSpaceAndInformationSeparatorsWithOffsets(TextFolding.ForReading(text));
        var matches = Array.ConvertAll(keys, k => compact.IndexOf(k, StringComparison.Ordinal));
        return Array.IndexOf(matches, -1) < 0
            && keys.Select((k, i) => Compact(PassageAround(text, offsets[matches[i]], offsets[matches[i] + k.Length - 1])))
                .Any(passage => names.Any(n => passage.Contains(Compact(n), StringComparison.Ordinal)));
    }

    private static string PassageAround(string text, int start, int end)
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
        return text[left..(right + 1)];
    }

    internal static string[] Parts(string quote) => [.. Ellipsis().Split(quote).Where(p => p.Any(c => !TextCharacters.IsWhiteSpaceOrInformationSeparator(c)))];

    internal static string Compact(string s) => TextSpacing.RemoveWhiteSpaceAndInformationSeparators(TextFolding.ForReading(s));

    private static bool IsPassageEnd(char c) => TextCharacters.IsSentenceOrLineEnd(c) || c == '…';

    [GeneratedRegex(@"(?:\.{3}|…|⋯)")]
    private static partial Regex Ellipsis();
}
