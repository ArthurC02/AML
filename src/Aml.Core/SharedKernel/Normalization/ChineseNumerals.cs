using System.Globalization;

namespace Aml.Core.SharedKernel.Normalization;

public static class ChineseNumerals
{
    public static int? Parse(string s) =>
        int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n
        : BelowThousand(s.Replace("廿", "二十", StringComparison.Ordinal).Replace("卅", "三十", StringComparison.Ordinal));

    private static int? BelowThousand(string s) => s switch
    {
        ['百', .. var rest] => 100 + AfterHundreds(rest),
        [var hundreds, '百', .. var rest] => Digit(hundreds) * 100 + AfterHundreds(rest),
        _ => BelowHundred(s),
    };

    private static int? AfterHundreds(string s) => s.TrimStart('零', '〇') is { Length: > 0 } rest ? BelowHundred(rest) : 0;

    private static int? BelowHundred(string s) => s switch
    {
        ['十'] => 10,
        [var ones] => Digit(ones),
        ['十', var ones] => 10 + Digit(ones),
        [var tens, '十'] => Digit(tens) * 10,
        [var tens, '十', var ones] => Digit(tens) * 10 + Digit(ones),
        _ => null,
    };

    private static int? Digit(char c) => "〇一二三四五六七八九".IndexOf(c, StringComparison.Ordinal) switch
    {
        >= 0 and var i => i,
        _ => c switch { '零' => 0, '兩' => 2, _ => null },
    };
}
