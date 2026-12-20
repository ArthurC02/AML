using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Ages;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Identifiers;

internal static partial class IdentifiersAfterName
{
    private const int MaxAfter = 200, MaxCommaItems = 6, MaxBracketItems = 12;

    internal static void After(string text, int end, CollectedIdentifiers found, Action? bounded)
    {
        var cut = text.Length - end > MaxAfter;
        var rest = text.AsSpan(end, Math.Min(MaxAfter, text.Length - end)).ToString();
        var spaced = rest.Length > 0 && char.IsWhiteSpace(rest[0]) && rest[0] != '\n';
        rest = rest.TrimStart(InlineSpaces);
        if (rest.Length == 0) return;
        if (rest[0] is '（' or '(') { Bracketed(rest, cut, found, bounded); return; }
        if (rest[0] is '，' or ',' || spaced) { Listed(rest, cut, found, bounded); return; }
        if (AgeRightAfter().Match(rest) is { Success: true } a) found.Add(NewsIdentifierKind.Age, a.Groups["a"].Value);
        else if (OccupationAfter().Match(rest) is { Success: true } o) found.Add(NewsIdentifierKind.Occupation, o.Value);
        else if (HomeAt().Match(rest) is { Success: true } h && !NotAHome().IsMatch(h.Groups["p"].Value)) found.Add(NewsIdentifierKind.Residence, h.Groups["p"].Value);
    }

    private static void Bracketed(string rest, bool cut, CollectedIdentifiers found, Action? bounded)
    {
        var close = rest.IndexOfAny(['）', ')'], 1);
        var inside = rest[1..(close < 0 ? rest.Length : close)];
        var stop = inside.AsSpan().IndexOfAny(SentenceEnds);
        if (stop >= 0) inside = inside[..stop];
        else if (close < 0 && cut) bounded?.Invoke();
        var items = inside.Split(ItemSeparators);
        if (items.Length > MaxBracketItems) bounded?.Invoke();
        foreach (var item in items.Take(MaxBracketItems)) found.AddItem(item);
    }

    // Only items that are identifiers by themselves: the first other clause ends the list, and then no bound was met.
    private static void Listed(string rest, bool cut, CollectedIdentifiers found, Action? bounded)
    {
        var list = rest[0] is '，' or ',' ? rest[1..] : rest;
        var stop = list.AsSpan().IndexOfAny(ListEnds);
        if (stop >= 0) list = list[..stop];
        var items = list.Split(ListSeparators, StringSplitOptions.RemoveEmptyEntries);
        var count = Math.Min(items.Length, MaxCommaItems);
        var read = 0;
        while (read < count && ListItemKind(items[read]) is { } kind) found.Add(kind, items[read++]);
        if (read == count && (items.Length > MaxCommaItems || (stop < 0 && cut))) bounded?.Invoke();
    }

    private static NewsIdentifierKind? ListItemKind(string item) =>
        IdentifierItem.Kind(item) is { } kind && kind is not (NewsIdentifierKind.Occupation or NewsIdentifierKind.Employer) ? kind : null;

    private static readonly SearchValues<char> SentenceEnds = SearchValues.Create(TextCharacters.CjkSentenceOrLineEnds);
    private static readonly SearchValues<char> ListEnds = SearchValues.Create(TextCharacters.CjkSentenceOrLineEnds + "（(");
    private static readonly char[] ItemSeparators = ['，', ',', '、', '；', ';', '/', '／'];
    private static readonly char[] InlineSpaces = TextCharacters.InlineSpaces.ToCharArray();
    private static readonly char[] ListSeparators = ['，', ',', .. InlineSpaces];

    [GeneratedRegex($@"^\s?(?:今年|現年|時年)\s?(?<a>{IdentifierItem.AgeNumber})|^(?<a>{StatedAgeForms.ThreeDigits}{StatedAgeForms.AgeUnit})")]
    private static partial Regex AgeRightAfter();

    private static readonly Regex OccupationAfterPattern = new($"^{IdentifierItem.OccupationAlternatives}");

    private static Regex OccupationAfter() => OccupationAfterPattern;

    [GeneratedRegex($@"^(?:位於|位在)(?<p>(?:{IdentifierItem.Places})[\p{{IsCJKUnifiedIdeographs}}\d０-９{TextCharacters.AddressMasks}之\-]{{0,30}}?)(?:之|的)?(?:住處|住所|居所|住居所|租屋處|戶籍地)")]
    private static partial Regex HomeAt();

    // 位於臺中市之公司及住處 names two places, the first not a home.
    [GeneratedRegex("公司|辦公|工廠|銀行|商行|店|及|與|和")]
    private static partial Regex NotAHome();
}
