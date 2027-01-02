using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Digest;

internal sealed record SourcePlace(string Text, int Start, int End)
{
    public static SourcePlace? Only(string quote, string text)
    {
        var (sought, read) = (TextFolding.ForReading(quote), TextFolding.ForReading(text));
        if (sought.Length == 0 || sought.EndsWith('…')) return null;
        var at = read.IndexOf(sought, StringComparison.Ordinal);
        return at >= 0 && at == read.LastIndexOf(sought, StringComparison.Ordinal) ? new(text.Substring(at, sought.Length), at, at + sought.Length) : null;
    }
}

internal sealed record UnresolvedQuote(IReadOnlyList<int> Rows, SourcePlace? Place)
{
    public static IReadOnlyList<UnresolvedQuote> In(IReadOnlyList<NewsEvent> events, string text) =>
        [.. events.Index().Where(row => row.Item.ActorBlank == NewsActorBlank.Unresolved)
            .Select(row => (row.Index, Place: SourcePlace.Only(row.Item.Quote, text)))
            .GroupBy(row => (row.Place, Alone: row.Place is null ? row.Index : -1), row => row.Index)
            .Select(rows => new UnresolvedQuote([.. rows], rows.Key.Place))];
}
