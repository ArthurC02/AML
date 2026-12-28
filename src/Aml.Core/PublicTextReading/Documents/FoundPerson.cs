using Aml.Core.PublicTextReading.Ages;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PublicTextReading.Documents;

public sealed record FoundPerson(string Name, IReadOnlyList<(int At, int Length)> Spans, IReadOnlyList<string> Roles, NewsParty? Party,
    IReadOnlyList<NewsIdentifier> Identifiers, IReadOnlyList<DocumentEvent> Events, PersonReadBy ReadBy)
{
    internal const int MaxOccurrences = 1000;

    internal PersonNews News(string text) => new([text], Spans.Select(m => text.Substring(m.At, m.Length)).Distinct(StringComparer.Ordinal));

    internal DocumentPerson Read(ProfileKey key, PersonNews news)
    {
        var (text, forms) = (news.Texts[0], news.Names);
        var ((stage, basis), codes, readers) = NewsStages.Read(news);
        return new DocumentPerson(key, Name, forms, Roles, Party, [.. Spans.Select(m => new DocumentMention(m.At, m.Length))],
            [.. Identifiers.Select(id => new DocumentIdentifier(id.Kind, id.Text, id.Number, Locate(text, id.Text)))],
            StatedAges.FindStatedAge(text, forms),
            [.. Stated(NewsIdentifierKind.BirthDate).Select(NewsBirthDates.Parse).OfType<PartialDate>().Distinct()],
            StatedGender(), stage, basis, readers, codes, Events, ReadBy);
    }

    private Gender? StatedGender() =>
        Stated(NewsIdentifierKind.Gender).Select(t => t[0]).Where(c => c is IdentifierWords.Male or IdentifierWords.Female).Distinct().ToList() switch
        {
            [IdentifierWords.Male] => Gender.Male,
            [IdentifierWords.Female] => Gender.Female,
            _ => null,
        };

    private IEnumerable<string> Stated(NewsIdentifierKind kind) =>
        Identifiers.Where(i => i.Kind == kind && !string.IsNullOrEmpty(i.Text)).Select(i => i.Text!);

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
