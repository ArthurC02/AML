using Aml.Core.PublicTextReading.Ages;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Stages.Rules;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Documents;

public sealed record FoundPerson(string Name, IReadOnlyList<DocumentMention> Spans, IReadOnlyList<string> Roles, NewsPartyRole? Party,
    IReadOnlyList<NewsIdentifier> Identifiers, IReadOnlyList<DocumentEvent> Events, PersonReadBy ReadBy)
{
    internal const int MaxOccurrences = 1000;

    internal DocumentPerson Read(ProfileKey key, string text)
    {
        string[] forms = [.. Spans.Select(m => text.Substring(m.At, m.Length)).Distinct(StringComparer.Ordinal)];
        var (stage, basis) = LegalStageReading.FromNews(text, forms);
        return new DocumentPerson(key, Name, forms, Roles, Party, Spans,
            [.. Identifiers.Select(id => new DocumentIdentifier(id.Kind, id.Text, id.Number, Locate(text, id.Text)))],
            StatedAges.FindStatedAge(text, forms),
            [.. Identifiers.Where(i => i.Kind == NewsIdentifierKind.BirthDate).Select(i => NewsBirthDates.Parse(i.Text ?? "")).OfType<PartialDate>().Distinct()],
            NewsGenders.OnlyStated(Identifiers), stage, basis, Events, ReadBy);
    }

    private int? Locate(string text, string? value) => Spans.Count == 0 ? null
        : WordPlaces.Every(text, value ?? "", StringComparison.Ordinal).Take(MaxOccurrences).Select(at => (int?)at).MinBy(at => Distance(at!.Value));

    private int Distance(int at)
    {
        var nearest = int.MaxValue;
        foreach (var m in Spans) nearest = Math.Min(nearest, Math.Abs(at - m.At));
        return nearest;
    }
}
