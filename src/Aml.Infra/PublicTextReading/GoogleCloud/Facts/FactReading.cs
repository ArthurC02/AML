using System.Globalization;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Pages;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Facts;

internal sealed record FactReading(PageRecord Page, DateTimeOffset At)
{
    public string DocumentKey { get; } = Page.DocumentKey;
    public string ReadAt { get; } = Instant(At);
    public string ExtractionId => $"{DocumentKey}@{ReadAt}";

    public static string Instant(DateTimeOffset at) => at.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);
}

internal sealed record PersonFact(FactReading Reading, PagePerson Person)
{
    public int Number { get; } = NumberIn(Person.ProfileKey.ToString());

    private static int NumberIn(string key) => int.Parse(key.AsSpan(key.LastIndexOf('-') + 1), NumberStyles.None, CultureInfo.InvariantCulture);
}

internal sealed record NameKeyFact(FactReading Reading, string Key)
{
    public static IEnumerable<NameKeyFact> Of(FactReading reading) =>
        PersonKeys.Of((reading.Page.Persons ?? []).SelectMany(p => p.UnmaskedNames())).Select(key => new NameKeyFact(reading, key));
}

internal sealed record EventFact(FactReading Reading, PageEvent Event, int Number, int? PersonNumber);
