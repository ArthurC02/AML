using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Ages;

/// <summary>The number an age form states, and when it is none: extraction-and-normalization.md#ages-in-source-text.</summary>
internal static class StatedAgeValue
{
    internal const int MinAge = 1;
    internal const int MaxAge = 120;

    internal static bool TouchesOtherDigit(string text, Group n) =>
        n.Success && n.Length > 0 && char.IsAsciiDigit(n.Value[0]) && TextCharacters.TouchesDecimalDigit(text, n.Index, n.Length);

    /// <summary>A closed form's age; 時年 or 時 makes it the age at the reported event, not at the report date.</summary>
    internal static StatedAge? Of(Match m, bool uncertain) =>
        m.Success && Plausible(ChineseNumerals.Parse(m.Groups["n"].Value)) is { } age ? new StatedAge(age, m.Groups["event"].Success, uncertain) : null;

    internal static int? Plausible(int? age) => age is >= MinAge and <= MaxAge ? age : null;
}
