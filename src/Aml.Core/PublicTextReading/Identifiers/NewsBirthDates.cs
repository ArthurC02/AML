using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.PublicTextReading.Identifiers;

public static partial class NewsBirthDates
{
    public static PartialDate? Parse(string text)
    {
        var m = BirthText().Match(WrittenText.ForCues(text));
        if (!m.Success) return null;
        var (y, mo, d) = (m.Groups["y"], m.Groups["m"], m.Groups["d"]);
        var date = y.Value + IdentifierWords.YearMark + (mo.Success ? mo.Value + IdentifierWords.MonthMark : "") + (d.Success ? d.Value + IdentifierWords.DayMark : "");
        return PartialDate.Parse(int.Parse(y.Value, CultureInfo.InvariantCulture) < PartialDate.FirstGregorianYear ? PartialDate.RocEraMarker + date : date);
    }

    [GeneratedRegex(@"^(?<born>出?生[於于]\s?)?(?:民國)?\s?(?<y>[0-9]{2,4})\s?年(?:次$|(?:\s?(?<m>[0-9]{1,2})\s?月(?:\s?(?<d>[0-9]{1,2})\s?日)?)?(?(born)|\s?出?生)$)")]
    private static partial Regex BirthText();
}
