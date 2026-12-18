using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading.Ages;

/// <summary>The 分別 lists of extraction-and-normalization.md#ages-in-source-text.</summary>
internal static class RespectivelyAges
{
    private const string Respectively = "分別";

    // 甲、乙分別為44歲、45歲: the names before 分別 pair up in order with the ages after it; bare numbers are no ages.
    internal static List<(int Age, bool Uncertain)> AgesFromRespectivelyLists(string sentence, IReadOnlyList<string> names, Action? invalidAge)
    {
        var all = new List<(int Age, bool Uncertain)>();
        for (var at = sentence.IndexOf(Respectively, StringComparison.Ordinal); at >= 0; at = sentence.IndexOf(Respectively, at + Respectively.Length, StringComparison.Ordinal))
            all.AddRange(AgesFromRespectivelyList(sentence, at, names, invalidAge));
        return all;
    }

    private static List<(int Age, bool Uncertain)> AgesFromRespectivelyList(string sentence, int at, IReadOnlyList<string> names, Action? invalidAge)
    {
        if (at == 0) return []; // nothing before 分別 names anyone
        var who = Regex.Match(sentence[..at], "[\\p{IsCJKUnifiedIdeographs}、和及與]+$").Value.Split('、', '和', '及', '與');
        var list = sentence[(at + Respectively.Length)..].TrimStart('為', ' ');
        var found = Regex.Matches(list, $"\\G{StatedAgeForms.AgeNumber}(?:{StatedAgeForms.AgeUnit})?\\s?[、，,和及]?\\s?");
        if (!found.Any(m => m.Value.Contains('歲', StringComparison.Ordinal) || m.Value.Contains('岁', StringComparison.Ordinal))) return [];
        if (found.Any(m => StatedAgeValue.TouchesOtherDigit(list, m.Groups["n"]))) return [];
        var ages = found.Select(m => StatedAgeValue.Plausible(ChineseNumerals.Parse(m.Groups["n"].Value))).ToList();
        if (ages.Count != who.Length) return [];
        var mine = Enumerable.Range(0, who.Length)
            .Select(i => (Index: i, Names: names.Where(n => who[i].EndsWith(n, StringComparison.Ordinal)).ToList()))
            .Where(x => x.Names.Count > 0).ToList();
        if (mine.Count == 0) return [];
        if (mine.Any(x => ages[x.Index] is null)) invalidAge?.Invoke();
        if (ages.Any(a => a is null)) return [];
        return [.. mine.Select(x => (ages[x.Index]!.Value, !x.Names.Any(n => WholeMentions.IsWholeOnLeft(who[x.Index], who[x.Index].Length - n.Length))))];
    }
}
