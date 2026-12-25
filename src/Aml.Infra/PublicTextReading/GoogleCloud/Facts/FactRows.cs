using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Aml.Core.PublicTextReading.Pages;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Facts;

/// <summary>A row as JSON, every column of its table present; Key: its value of the table's RowKey.</summary>
internal sealed record FactRow(FactTable Table, string Key, string Json)
{
    public int Bytes { get; } = Encoding.UTF8.GetByteCount(Json);
}

internal static class FactRows
{
    /// <summary>A request may be 10 MB, and escaping a row's JSON inside the request's at most doubles it.</summary>
    public const int MaxRequestRowBytes = 4 * 1024 * 1024;

    /// <summary>Escapes what JSON must and leaves the rest as written.</summary>
    public static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The document first and the extraction last: a reading with no extraction row is not whole. A page not READ has no reading.</summary>
    public static IReadOnlyList<FactRow> Of(FactReading reading)
    {
        var document = Row(FactTables.Document, reading);
        if (reading.Page.Status != PageStatus.Read) return [document];
        var persons = (reading.Page.Persons ?? []).Select(p => new PersonFact(reading, p)).ToList();
        var events = persons.SelectMany(p => p.Person.Events, (p, e) => (Event: e, Person: (int?)p.Number))
            .Concat((reading.Page.OtherEvents ?? []).Select(e => (Event: e, Person: (int?)null)))
            .Select((e, i) => new EventFact(reading, e.Event, i + 1, e.Person));
        return [document, .. persons.Select(p => Row(FactTables.Person, p)), .. events.Select(e => Row(FactTables.Event, e)),
            .. NameKeyFact.Of(reading).Select(k => Row(FactTables.NameKey, k)), Row(FactTables.Extraction, reading)];
    }

    /// <summary>In order, each part within the bound; a row over it alone is a part of its own, for the API to refuse.</summary>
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
