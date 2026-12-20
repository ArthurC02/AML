using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Identifiers;

internal static partial class JudgmentPartyLines
{
    // A judgment writes a party over several lines: the next ones, while they are an ID number or a residence.
    internal static void PartyLines(string text, int end, CollectedIdentifiers found)
    {
        var at = text.IndexOf('\n', end);
        if (at - end > MaxPartyLine) return;
        for (var n = 0; n < MaxPartyLines && at >= 0; n++) at = AddPartyLine(text, at, found);
    }

    // The line after the break at `at`; the next break, or -1 when the line is no ID number or residence and ends the party.
    private static int AddPartyLine(string text, int at, CollectedIdentifiers found)
    {
        var next = text.IndexOf('\n', at + 1);
        var line = text[(at + 1)..(next < 0 ? text.Length : next)].Trim();
        if (IdentifierItem.Kind(line) is null && line.AsSpan().IndexOfAny(PartyLineEnds) is var stop and >= 0) line = line[..stop];
        var kind = IdentifierItem.Kind(line);
        // A bare place on a line of its own is a heading or a dateline, not the party's home.
        if (kind is not (NewsIdentifierKind.IdNumber or NewsIdentifierKind.Residence) || (kind == NewsIdentifierKind.Residence && !HomeWord().IsMatch(line))) return -1;
        found.Add(kind.Value, line);
        return next;
    }

    private static readonly SearchValues<char> PartyLineEnds = SearchValues.Create(TextCharacters.InlineSpaces + "（(，,。；");
    private const int MaxPartyLines = 3, MaxPartyLine = 60;

    [GeneratedRegex("^(?:住|居|設籍|戶籍)")]
    private static partial Regex HomeWord();
}
