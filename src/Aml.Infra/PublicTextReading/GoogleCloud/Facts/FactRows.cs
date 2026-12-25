using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Aml.Core.PublicTextReading.Documents;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Facts;

internal sealed record FactRow(FactTable Table, string Key, string Json)
{
    public int Bytes { get; } = Encoding.UTF8.GetByteCount(Json);
}

internal static class FactRows
{
    public const int MaxRequestRowBytes = 4 * 1024 * 1024;

    public static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static IReadOnlyList<FactRow> Of(FactReading reading)
    {
        var document = Row(FactTables.Document, reading);
        if (reading.Record.Status != DocumentStatus.Read) return [document];
        var persons = (reading.Record.Persons ?? []).Select(p => new PersonFact(reading, p)).ToList();
        var events = persons.SelectMany(p => p.Person.Events, (p, e) => (Event: e, Person: (int?)p.Number))
            .Concat((reading.Record.OtherEvents ?? []).Select(e => (Event: e, Person: (int?)null)))
            .Select((e, i) => new EventFact(reading, e.Event, i + 1, e.Person));
        return [document, .. persons.Select(p => Row(FactTables.Person, p)), .. events.Select(e => Row(FactTables.Event, e)),
            .. NameKeyFact.Of(reading).Select(k => Row(FactTables.NameKey, k)), Row(FactTables.Extraction, reading)];
    }

    public static IReadOnlyList<IReadOnlyList<FactRow>> Parts(IReadOnlyList<FactRow> rows)
    {
        var (part, bytes) = (0, 0);
        int PartOf(FactRow row)
        {
            if (bytes > 0 && bytes + row.Bytes > MaxRequestRowBytes) (part, bytes) = (part + 1, 0);
            bytes += row.Bytes;
            return part;
        }
        return [.. rows.GroupBy(PartOf).Select(g => g.ToList())];
    }

    private static FactRow Row<T>(FactTable<T> table, T source)
    {
        var cells = FactColumn.Row(table.Cells, source);
        return new(table, string.Create(CultureInfo.InvariantCulture, $"{cells[table.RowKey]}"), JsonSerializer.Serialize(cells, Json));
    }
}
