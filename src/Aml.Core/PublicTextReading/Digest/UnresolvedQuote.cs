using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Digest;

internal sealed record SourcePlace(string Text, int Start, int End);

internal sealed record UnresolvedQuote(IReadOnlyList<int> Rows, SourcePlace? Place)
{
    public static IReadOnlyList<UnresolvedQuote> In(IReadOnlyList<NewsEvent> events, string text)
    {
        var read = TextFolding.ForReading(text);
        return [.. events.Index().Where(row => row.Item.ActorBlank == NewsActorBlank.Unresolved)
            .Select(row => (row.Index, Place: OnlyPlace(TextFolding.ForReading(row.Item.Quote), read, text)))
            .GroupBy(row => (row.Place, Alone: row.Place is null ? row.Index : -1), row => row.Index)
            .Select(rows => new UnresolvedQuote([.. rows], rows.Key.Place))];
    }

    private static SourcePlace? OnlyPlace(string quote, string read, string text)
    {
        if (quote.Length == 0 || quote.EndsWith('…')) return null;
        var at = read.IndexOf(quote, StringComparison.Ordinal);
        return at >= 0 && at == read.LastIndexOf(quote, StringComparison.Ordinal) ? new(text.Substring(at, quote.Length), at, at + quote.Length) : null;
    }
}
