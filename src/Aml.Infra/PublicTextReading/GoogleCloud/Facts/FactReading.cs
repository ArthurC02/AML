using System.Globalization;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Pages;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Facts;

/// <summary>One reading of a page, named by the page and the instant it was read.</summary>
internal sealed record FactReading(PageRecord Page, DateTimeOffset At)
{
    public string DocumentKey { get; } = Page.DocumentKey;
    public string ReadAt { get; } = Instant(At);
    public string ExtractionId => $"{DocumentKey}@{ReadAt}";

    /// <summary>Cut to the microsecond, all that BigQuery stores: a finer instant would never equal its stored self.</summary>
    public static string Instant(DateTimeOffset at) => at.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);
}

internal sealed record PersonFact(FactReading Reading, PagePerson Person)
{
    public int Number { get; } = NumberIn(Person.ProfileKey.ToString());

    // The key is <document key>-<n>.
    private static int NumberIn(string key) => int.Parse(key.AsSpan(key.LastIndexOf('-') + 1), NumberStyles.None, CultureInfo.InvariantCulture);
}

/// <summary>Finds the page and says nothing of its persons, which a lookup reads on the page itself: nothing here can go stale but the name.</summary>
internal sealed record NameKeyFact(FactReading Reading, string Key)
{
    public static IEnumerable<NameKeyFact> Of(FactReading reading) =>
        PersonKeys.Of((reading.Page.Persons ?? []).SelectMany(p => p.UnmaskedNames())).Select(key => new NameKeyFact(reading, key));
}

internal sealed record EventFact(FactReading Reading, PageEvent Event, int Number, int? PersonNumber);
