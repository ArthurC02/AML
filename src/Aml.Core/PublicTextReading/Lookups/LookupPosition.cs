using System.Globalization;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PublicTextReading.Lookups;

public sealed record LookupPosition(DocumentId DocumentId, int Passed = 0, long Reading = 0)
{
    private const char Separator = '-';

    public static LookupPosition In(DocumentRecord document, int passed) => passed == 0 ? new(document.DocumentId) : new(document.DocumentId, passed, ReadingOf(document));

    public bool IsPast(DocumentId document) => string.CompareOrdinal(document.ToString(), DocumentId.ToString()) < 0;

    public int PassedOf(DocumentRecord document) => document.DocumentId == DocumentId && ReadingOf(document) == Reading ? Passed : 0;

    private static long ReadingOf(DocumentRecord document) => document.FetchedAt?.UtcTicks ?? 0;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{DocumentId}{Separator}{Passed}{Separator}{Reading}");

    public static bool TryParse(string text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out LookupPosition? position)
    {
        position = text.Split(Separator) is [var document, var passed, var reading] && DocumentId.TryParse(document, out var id)
            && int.TryParse(passed, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && long.TryParse(reading, NumberStyles.None, CultureInfo.InvariantCulture, out var at)
            ? new(id, n, at) : null;
        if (position?.ToString() != text) position = null;
        return position is not null;
    }
}
