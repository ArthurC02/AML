using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.Normalization;
using Aml.Core.Shared;

namespace Aml.Core.PublicText;

internal static partial class NewsBirthDates
{
    private const int FirstGregorianYear = 1000;

    /// <summary>民國70年1月1日生, 70年1月生, 1981年1月1日出生, 70年次: a year under 1000 is a ROC year, as news and judgments in Taiwan write it.</summary>
    internal static PartialDate? Parse(string text)
    {
        var m = BirthText().Match(CjkText.HalfWidth(text));
        if (!m.Success) return null;
        var parts = new[] { m.Groups["y"], m.Groups["m"], m.Groups["d"] }.Where(x => x.Success).Select(x => x.Value).ToArray();
        return int.Parse(parts[0], CultureInfo.InvariantCulture) < FirstGregorianYear
            ? PartialDate.Parse($"民國{parts[0]}年{string.Join("月", parts[1..])}")
            : PartialDate.Parse(string.Join("/", parts));
    }

    // [0-9], not \d: \d also takes digits of other scripts, which int.Parse refuses.
    [GeneratedRegex(@"^(?:民國)?\s?(?<y>[0-9]{2,4})\s?年(?:次$|(?:\s?(?<m>[0-9]{1,2})\s?月(?:\s?(?<d>[0-9]{1,2})\s?日)?)?\s?出?生$)")]
    private static partial Regex BirthText();
}
