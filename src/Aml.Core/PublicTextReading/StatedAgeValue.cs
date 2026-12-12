using System.Text.RegularExpressions;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading;

/// <summary>The number an age form states, and when it is none: extraction-and-normalization.md#ages-in-source-text.</summary>
internal static class StatedAgeValue
{
    internal static bool TouchesOtherDigit(string text, Group n) =>
        n.Success && n.Length > 0 && char.IsAsciiDigit(n.Value[0]) && TextCharacters.TouchesDecimalDigit(text, n.Index, n.Length);

    // 時年 states the age at the reported event, not at the report date.
    internal static (int Age, bool StatedAtEventTime)? StatedAge(Match m) =>
        m.Success && Plausible(ChineseNumerals.Parse(m.Groups["n"].Value)) is { } age ? (age, m.Groups["event"].Success) : null;

    internal static int? Plausible(int? age) => age is >= MinAge and <= MaxAge ? age : null;

    internal const int MinAge = 1;
    internal const int MaxAge = 120;
}
