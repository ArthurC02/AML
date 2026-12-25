using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Infra.PublicTextReading.GoogleCloud.Facts.FactColumn;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Facts;

internal abstract record FactTable(string Name, string? Partition, string RowKey, IReadOnlyList<FactColumn> Columns);

internal sealed record FactTable<T>(string Name, string? Partition, string RowKey, IReadOnlyList<FactColumn<T>> Cells) : FactTable(Name, Partition, RowKey, Cells);

internal static class FactTables
{
    private const int SchemaVersion = 1;

    public static readonly FactTable<FactReading> Document = new("document", "fetched_at", "document_key",
    [
        new("document_key", Text, Required, r => r.DocumentKey),
        new("kind", Text, Optional, _ => null),
        new("url", Text, Optional, r => r.Record.Url),
        new("final_url", Text, Optional, r => r.Record.FinalUrl),
        new("publisher", Text, Optional, _ => null),
        new("title", Text, Optional, r => r.Record.Title),
        new("fetched_at", Instant, Required, r => r.Record.FetchedAt is { } at ? FactReading.Instant(at) : null),
        new("content_hash", Text, Optional, r => r.Record.ContentHash),
        new("text_uri", Text, Optional, _ => null),
        new("published_on", Text, Optional, r => r.Record.PublishedOn?.ToString()),
        new("published_on_precision", Text, Optional, r => Code(r.Record.PublishedOn?.Precision)),
        new("published_on_source", Text, Optional, r => Code(r.Record.PublishedOnSource)),
        new("status", Text, Required, r => EnumCodes.Code(r.Record.Status)),
        new("problem", Text, Optional, r => r.Record.Problem),
    ]);

    public static readonly FactTable<FactReading> Extraction = new("extraction", "read_at", "extraction_id",
    [
        new("extraction_id", Text, Required, r => r.ExtractionId),
        new("document_key", Text, Required, r => r.DocumentKey),
        new("content_hash", Text, Required, r => r.Record.ContentHash),
        new("schema_version", Whole, Required, _ => SchemaVersion),
        new("pipeline_version", Text, Optional, _ => null),
        new("rules_version", Text, Optional, _ => null),
        Records("models", (FactReading _) => Array.Empty<(string? Name, string? Version)>(),
            new("name", Text, Optional, m => m.Name),
            new("version", Text, Optional, m => m.Version)),
        new("prompt_hash", Text, Optional, _ => null),
        new("read_at", Instant, Required, r => r.ReadAt),
        new("findings", Text, Repeated, _ => Array.Empty<string>()),
    ]);

    public static readonly FactTable<PersonFact> Person = new("person", "read_at", "person_n",
    [
        new("extraction_id", Text, Required, p => p.Reading.ExtractionId),
        new("document_key", Text, Required, p => p.Reading.DocumentKey),
        new("read_at", Instant, Required, p => p.Reading.ReadAt),
        new("person_n", Whole, Required, p => p.Number),
        new("name", Text, Required, p => p.Person.Name),
        new("forms", Text, Repeated, p => p.Person.Forms),
        new("masked", Flag, Optional, _ => null),
        new("roles", Text, Repeated, p => p.Person.Roles),
        new("party", Text, Optional, p => Code(p.Person.Party)),
        new("read_by", Text, Required, p => EnumCodes.Code(p.Person.ReadBy)),
        new("stated_age", Whole, Optional, p => p.Person.StatedAge),
        Records("stated_birth_dates", (PersonFact p) => p.Person.StatedBirthDates,
            new("value", Text, Required, d => d.ToString()),
            new("precision", Text, Required, d => EnumCodes.Code(d.Precision))),
        new("stated_gender", Text, Optional, p => Code(p.Person.StatedGender)),
        Records("identifiers", (PersonFact p) => p.Person.Identifiers,
            new("kind", Text, Required, i => EnumCodes.Code(i.Kind)),
            new("value", Text, Optional, i => i.Kind == NewsIdentifierKind.IdNumber ? i.Number : i.Text)),
        new("residence", Text, Repeated, p => Written(p, NewsIdentifierKind.Residence)),
        new("occupation", Text, Repeated, p => Written(p, NewsIdentifierKind.Occupation)),
        new("stage", Text, Required, p => EnumCodes.Code(p.Person.Stage)),
        new("stage_basis", Text, Optional, p => p.Person.StageBasis),
        new("stage_reason_codes", Text, Repeated, p => p.Person.StageReasonCodes),
        Records("stage_readers", (PersonFact p) => p.Person.StageReaders ?? [],
            new("reader", Text, Required, s => s.Reader),
            new("stage", Text, Optional, s => Code(s.Stage)),
            new("quote", Text, Optional, s => s.Quote)),
        Records("evidence", (PersonFact p) => Places(p.Person),
            new("field", Text, Optional, e => e.Field),
            new("quote", Text, Optional, _ => null),
            new("offset", Whole, Optional, e => e.At),
            new("length", Whole, Optional, e => e.Length)),
    ]);

    public static readonly FactTable<EventFact> Event = new("event", "read_at", "event_n",
    [
        new("extraction_id", Text, Required, e => e.Reading.ExtractionId),
        new("document_key", Text, Required, e => e.Reading.DocumentKey),
        new("read_at", Instant, Required, e => e.Reading.ReadAt),
        new("event_n", Whole, Required, e => e.Number),
        new("person_n", Whole, Optional, e => e.PersonNumber),
        new("step", Text, Required, e => EnumCodes.Code(e.Event.Event.Type)),
        new("offence_category", Text, Repeated, e => e.Event.Event.OffenceCategories),
        new("court", Text, Optional, _ => null),
        new("case_number", Text, Optional, _ => null),
        Records("dates", (EventFact e) => Dates(e.Event.Event),
            new("text", Text, Optional, d => d.Text),
            new("value", Text, Optional, d => d.Value?.ToString()),
            new("precision", Text, Optional, d => Code(d.Value?.Precision))),
        new("certainty", Text, Required, e => EnumCodes.Code(e.Event.Event.Certainty)),
        new("quote", Text, Required, e => e.Event.Event.Quote),
        new("offset", Whole, Optional, e => e.Event.At),
        new("length", Whole, Optional, _ => null),
    ]);

    public static readonly FactTable<NameKeyFact> NameKey = new("name_key", null, "name_key",
    [
        new("name_key", Text, Required, k => k.Key),
        new("document_key", Text, Required, k => k.Reading.DocumentKey),
    ]);

    private static string? Code<T>(T? value) where T : struct, Enum => value is { } known ? EnumCodes.Code(known) : null;

    private static List<string> Written(PersonFact person, NewsIdentifierKind kind) =>
        [.. person.Person.Identifiers.Where(i => i.Kind == kind).Select(i => i.Text).OfType<string>()];

    private static IEnumerable<(string Field, int At, int? Length)> Places(DocumentPerson person) =>
        person.Mentions.Select(m => ("name", m.At, (int?)m.Length))
            .Concat(person.Identifiers.Where(i => i.At is not null).Select(i => ("identifiers", i.At!.Value, i.Text?.Length)));

    private static IEnumerable<(string? Text, PartialDate? Value)> Dates(NewsEvent e) => e.Date is null && e.DateValue is null ? [] : [(e.Date, e.DateValue)];
}
