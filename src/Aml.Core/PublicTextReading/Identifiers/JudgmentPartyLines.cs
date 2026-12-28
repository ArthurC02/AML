using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Identifiers;

internal static partial class JudgmentPartyLines
{
    internal static void PartyLines(WrittenText text, int end, CollectedIdentifiers found)
    {
        var at = text.Read.IndexOf('\n', end);
        if (at - end > MaxPartyLine) return;
        for (var n = 0; n < MaxPartyLines && at >= 0; n++) at = AddPartyLine(text, at, found);
    }

    private static int AddPartyLine(WrittenText text, int at, CollectedIdentifiers found)
    {
        var next = text.Read.IndexOf('\n', at + 1);
        var line = text.Part(at + 1, (next < 0 ? text.Read.Length : next) - at - 1).Trim();
        if (IdentifierItem.Kind(line.Read) is null && line.Read.AsSpan().IndexOfAny(PartyLineEnds) is var stop and >= 0) line = line.Part(0, stop);
        var kind = IdentifierItem.Kind(line.Read);
        if (kind is not (NewsIdentifierKind.IdNumber or NewsIdentifierKind.Residence) || (kind == NewsIdentifierKind.Residence && !HomeWord().IsMatch(line.Read))) return -1;
        found.Add(kind.Value, line);
        return next;
    }

    private static readonly SearchValues<char> PartyLineEnds = SearchValues.Create(TextCharacters.InlineSpaces + "（(，,。；");
    private const int MaxPartyLines = 3, MaxPartyLine = 60;

    [GeneratedRegex("^(?:住|居|設籍|戶籍)")]
    private static partial Regex HomeWord();
}
