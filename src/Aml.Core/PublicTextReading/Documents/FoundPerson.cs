using Aml.Core.PublicTextReading.Ages;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Stages.Rules;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;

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

    private int? Locate(string text, string? value) => string.IsNullOrEmpty(value) ? null : NearestOccurrence(text, value);

    private int? NearestOccurrence(string text, string value)
    {
        (int? At, int Distance) best = (null, int.MaxValue);
        var at = text.IndexOf(value, StringComparison.Ordinal);
        for (var n = 0; at >= 0 && n < MaxOccurrences; n++, at = text.IndexOf(value, at + 1, StringComparison.Ordinal))
            best = Distance(at) is var d && d < best.Distance ? (at, d) : best;
        return best.At;
    }

    private int Distance(int at)
    {
        var nearest = int.MaxValue;
        foreach (var m in Spans) nearest = Math.Min(nearest, Math.Abs(at - m.At));
        return nearest;
    }
}
