namespace Aml.Core.SharedKernel;

internal static class Phrasing
{
    public const string ListSeparator = "、";
    public const string PartSeparator = "；";

    public static string Join(IEnumerable<string> values) => string.Join(ListSeparator, values);

    public static string JoinParts(IEnumerable<string> parts) => string.Join(PartSeparator, parts);

    public static string Sentence(string text) => text + "。";

    public static string InBrackets(string? text) => $"（{text}）";
}
