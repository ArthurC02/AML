using System.Globalization;
using System.Net;
using System.Text.Json;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.GoogleCloud;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Facts;

/// <summary>The whole name_key table, read as rows and never by a query, whose parameters a job history would keep
/// (cloud-platform.md#packages-of-work): no name looked up ever leaves this process.</summary>
public sealed class PersonIndex(GoogleApi api, FactStoreSettings settings)
{
    private static readonly string Fields = string.Join(',', FactTables.NameKey.Columns.Select(c => c.Name));

    public async Task<KeyedPages> ReadAsync(CancellationToken ct)
    {
        var read = new KeyedPages.Builder();
        var removed = new HashSet<string>(StringComparer.Ordinal);
        await ReadAsync(FactStatements.Tombstone, FactStatements.DocumentKey, row => Remove(read, row, removed), ct).ConfigureAwait(false);
        await ReadAsync(FactTables.NameKey.Name, Fields, row => Add(read, row, removed), ct).ConfigureAwait(false);
        return read.Build();
    }

    private static void Remove(KeyedPages.Builder read, JsonElement row, HashSet<string> removed)
    {
        if (Text(row, 0) is { } document) removed.Add(document);
        else read.Skipped++;
    }

    // One row this version cannot read must not cost every other: it is counted.
    private static void Add(KeyedPages.Builder read, JsonElement row, HashSet<string> removed)
    {
        var document = Text(row, 1);
        if (document is not null && removed.Contains(document)) return;
        if (Text(row, 0) is { Length: > 0 } key && DocumentKeys.TryRead(document, out var source, out var page)) read.Add(key, page, source);
        else read.Skipped++;
    }

    // A row is {"f":[{"v":"…"},…]}, each value a string or null, in the table's column order.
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
            // Not passed on: a parser's message quotes the answer.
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
