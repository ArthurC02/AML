using System.Text.RegularExpressions;

namespace Aml.Infra.PublicTextReading.Web.Pdf;

public static partial class RepeatedLines
{
    public static List<List<string>> Strip(IReadOnlyList<string> parts, int minParts)
    {
        var lines = parts.Select(p => p.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList()).ToList();
        var inParts = lines.SelectMany(part => part.Select(Shape).Distinct(StringComparer.Ordinal))
            .GroupBy(s => s, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        return lines.Select(part => part.Where(l => inParts[Shape(l)] < minParts).ToList()).ToList();
    }

    private static string Shape(string line) => Digits().Replace(line, "#");

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();
}
