using System.Text;

namespace Aml.Core.Shared;

internal static class TextWidth
{
    internal static string HalfWidthDigits(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) sb.Append(c is >= '０' and <= '９' ? (char)(c - '０' + '0') : c);
        return sb.ToString();
    }
}
