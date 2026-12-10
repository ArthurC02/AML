using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading;

internal static partial class NewsBirthDates
{
    private const int FirstGregorianYear = 1000;

    /// <summary>民國70年1月1日生, 70年1月生, 1981年1月1日出生, 70年次: a year under 1000 is a ROC year, as news and judgments in Taiwan write it.</summary>
    internal static PartialDate? Parse(string text)
    {
        var m = BirthText().Match(CjkText.HalfWidth(text));
        if (!m.Success) return null;
        var (y, mo, d) = (m.Groups["y"], m.Groups["m"], m.Groups["d"]);
        // Read in its CJK form, so a 0 month or day is unparseable in both eras.
        var date = $"{y.Value}年" + (mo.Success ? $"{mo.Value}月" : "") + (d.Success ? $"{d.Value}日" : "");
        return PartialDate.Parse(int.Parse(y.Value, CultureInfo.InvariantCulture) < FirstGregorianYear ? "民國" + date : date);
    }

    // [0-9], not \d: extraction-and-normalization.md#text-cleaning.
    [GeneratedRegex(@"^(?:民國)?\s?(?<y>[0-9]{2,4})\s?年(?:次$|(?:\s?(?<m>[0-9]{1,2})\s?月(?:\s?(?<d>[0-9]{1,2})\s?日)?)?\s?出?生$)")]
    private static partial Regex BirthText();
}
