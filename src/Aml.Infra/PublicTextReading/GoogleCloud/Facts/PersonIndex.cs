using System.Globalization;
using System.Net;
using System.Text.Json;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.GoogleCloud;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Facts;

public sealed class PersonIndex(GoogleApi api, FactStoreSettings settings)
{
    private static readonly string Fields = string.Join(',', FactTables.NameKey.Columns.Select(c => c.Name));

    public async Task<KeyedDocuments> ReadAsync(CancellationToken ct)
    {
        var read = new KeyedDocuments.Builder();
        var removed = new HashSet<string>(StringComparer.Ordinal);
        await ReadAsync(FactStatements.Tombstone, FactStatements.DocumentKey, row => Remove(read, row, removed), ct).ConfigureAwait(false);
        await ReadAsync(FactTables.NameKey.Name, Fields, row => Add(read, row, removed), ct).ConfigureAwait(false);
        return read.Build();
    }

    private static void Remove(KeyedDocuments.Builder read, JsonElement row, HashSet<string> removed)
    {
        if (Text(row, 0) is { } document) removed.Add(document);
        else read.Skipped++;
    }

    private static void Add(KeyedDocuments.Builder read, JsonElement row, HashSet<string> removed)
    {
        var documentKey = Text(row, 1);
        if (documentKey is not null && removed.Contains(documentKey)) return;
        if (Text(row, 0) is { Length: > 0 } key && DocumentKeys.TryRead(documentKey, out var source, out var document)) read.Add(key, document, source);
        else read.Skipped++;
    }

    private static string? Text(JsonElement row, int column) =>
        Within(row, "f", JsonValueKind.Array) is { } cells && cells.GetArrayLength() > column && Within(cells[column], "v", JsonValueKind.String) is { } value ? value.GetString() : null;

    private static JsonElement? Within(JsonElement element, string name, JsonValueKind kind) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == kind ? value : null;

    private async Task ReadAsync(string table, string fields, Action<JsonElement> take, CancellationToken ct)
    {
        var url = $"https://bigquery.googleapis.com/bigquery/v2/projects/{settings.Project}/datasets/{settings.Dataset}/tables/{table}/data?selectedFields={Uri.EscapeDataString(fields)}";
        var (rows, total, token) = (0L, 0L, (string?)null);
        do
        {
            var page = await PageAsync(token is null ? url : $"{url}&pageToken={Uri.EscapeDataString(token)}", take, ct).ConfigureAwait(false);
            (rows, total, token) = (rows + page.Rows, Math.Max(total, page.Total), page.Next);
        }
        while (token is not null);
        if (rows < total) throw new GoogleApiException(HttpStatusCode.OK, "BigQuery answered fewer rows than the table has.");
    }

    private async Task<(int Rows, long Total, string? Next)> PageAsync(string url, Action<JsonElement> take, CancellationToken ct)
    {
        using var answer = await api.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), ct).ConfigureAwait(false);
        try
        {
            await using var body = await answer.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var page = await JsonDocument.ParseAsync(body, cancellationToken: ct).ConfigureAwait(false);
            return Take(page.RootElement, take);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is not GoogleApiException)
        {
            throw new GoogleApiException(HttpStatusCode.OK, "BigQuery's rows could not be read.");
        }
    }

    private static (int Rows, long Total, string? Next) Take(JsonElement page, Action<JsonElement> take)
    {
        List<JsonElement> rows = page.TryGetProperty("rows", out var given) ? [.. given.EnumerateArray()] : [];
        rows.ForEach(take);
        return (rows.Count, long.Parse(page.GetProperty("totalRows").GetString()!, NumberStyles.None, CultureInfo.InvariantCulture),
            page.TryGetProperty("pageToken", out var next) && next.GetString() is { Length: > 0 } token ? token : null);
    }
}
