using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Aml.Tests;

internal static class CodePoints
{
    internal static string Chars(string written) =>
        Regex.Replace(written, "\\{([0-9A-F]{4,5})\\}", m => char.ConvertFromUtf32(int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)));

    internal static IEnumerable<Rune> Runes(string hex) => hex.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(h => new Rune(int.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
}
