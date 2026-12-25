using System.Globalization;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PublicTextReading.Lookups;

/// <summary>Where a lookup's next answer goes on: at a document, past its first persons if it still holds the reading they were
/// counted in, else from its first. It holds nothing of what was asked (platform-contract.md#operations).</summary>
/// <param name="Reading">The instant that reading was fetched, in ticks.</param>
public sealed record LookupPosition(PageId Page, int Passed = 0, long Reading = 0)
{
    private const char Separator = '-';

    public static LookupPosition In(PageRecord page, int passed) => passed == 0 ? new(page.PageId) : new(page.PageId, passed, ReadingOf(page));

    public bool IsPast(PageId page) => string.CompareOrdinal(page.ToString(), Page.ToString()) < 0;

    public int PassedOf(PageRecord page) => page.PageId == Page && ReadingOf(page) == Reading ? Passed : 0;

    private static long ReadingOf(PageRecord page) => page.FetchedAt?.UtcTicks ?? 0;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Page}{Separator}{Passed}{Separator}{Reading}");

    /// <summary>True only for text a position is written as.</summary>
    public static bool TryParse(string text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out LookupPosition? position)
    {
        position = text.Split(Separator) is [var page, var passed, var reading] && PageId.TryParse(page, out var id)
            && int.TryParse(passed, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && long.TryParse(reading, NumberStyles.None, CultureInfo.InvariantCulture, out var at)
            ? new(id, n, at) : null;
        if (position?.ToString() != text) position = null;
        return position is not null;
    }
}
