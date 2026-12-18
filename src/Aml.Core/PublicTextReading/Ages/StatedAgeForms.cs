using System.Text.RegularExpressions;

namespace Aml.Core.PublicTextReading.Ages;

/// <summary>extraction-and-normalization.md#ages-in-source-text.</summary>
internal static partial class StatedAgeForms
{
    // 40多歲 never matches, so approximate ages drop out. [0-9], not \d: extraction-and-normalization.md#text-cleaning.
    internal const string AsciiDigits = "(?<!\\d)[0-9]+(?!\\d)";
    internal const string AgeNumber = $"(?<n>{AsciiDigits}|[〇零一二兩三四五六七八九十廿卅百]{{1,5}})";
    internal const string AgeUnit = "\\s?(?:足|周|週)?[歲岁]";
    internal const string NotThresholdOrApproximation = "(?<![\\d〇零一二兩三四五六七八九十廿卅百]|滿|約|逾|近|超過|未滿|年滿)";

    private const string GenderFirst = "(?:[男女][，,、]\\s?)?";

    private const string WordBefore = @"(?<![\p{L}\p{M}\p{Nd}'’-])", WordAfter = @"(?![\p{L}\p{M}\p{Nd}'’-])";

    // Every age form holds one of these, so a sentence without any states no age.
    [GeneratedRegex("歲|岁|aged|year-old|years?\\s+old", RegexOptions.IgnoreCase)]
    internal static partial Regex AgeMarker();

    internal static Regex AgeAfterName(string name, bool asWord)
    {
        var n = NamePattern(name, asWord);
        return new Regex(
            $@"{n}\s?[（(，,]?\s?{GenderFirst}(?:今年|現年|(?<event>時年))?\s?{AgeNumber}{AgeUnit}|{n},?\s+aged\s+(?<n>{AsciiDigits})\b|{n},\s?(?<n>{AsciiDigits})\s+years?\s+old\b",
            RegexOptions.IgnoreCase);
    }

    internal static Regex AgeBeforeName(string name, bool asWord)
    {
        var n = NamePattern(name, asWord);
        return new Regex($@"(?:(?<event>時年)\s?)?{NotThresholdOrApproximation}{AgeNumber}{AgeUnit}的?{n}|\b(?<n>{AsciiDigits})-year-old\s+{n}", RegexOptions.IgnoreCase);
    }

    private static string NamePattern(string name, bool asWord) => asWord ? $"{WordBefore}{Regex.Escape(name)}{WordAfter}" : Regex.Escape(name);
}
