using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Platform;

namespace Aml.Infra.PublicTextReading.Platform;

internal sealed class DocumentStream(HashSet<string> asked, Func<string, string, bool> knownCode)
{
    private readonly HashSet<string> yielded = new(StringComparer.Ordinal);

    public async IAsyncEnumerable<SettledDocument> DocumentsAsync(HttpResponseMessage response, CancellationTokenSource idle, CancellationToken bounded,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        using var reader = new StreamReader(await ReadingAsync(() => response.Content.ReadAsStreamAsync(bounded), ct).ConfigureAwait(false), System.Text.Encoding.UTF8);
        var documents = LinesAsync(reader, idle, bounded, ct).TakeWhile(line => !line.Ended).Where(line => line.Document is not null).Select(line => line.Document!);
        await foreach (var document in documents.ConfigureAwait(false))
            yield return document;
    }

    private async IAsyncEnumerable<(bool Ended, SettledDocument? Document)> LinesAsync(StreamReader reader, CancellationTokenSource idle, CancellationToken bounded,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        while (true)
        {
            idle.CancelAfter(PlatformDocuments.IdleBound);
            var text = await ReadingAsync(() => reader.ReadLineAsync(bounded).AsTask(), ct).ConfigureAwait(false);
            idle.CancelAfter(Timeout.InfiniteTimeSpan);
            yield return Line(text);
        }
    }

    private static async Task<T> ReadingAsync<T>(Func<Task<T>> read, CancellationToken ct)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is IOException or HttpRequestException or OperationCanceledException)
        {
            throw new PlatformUnavailableException("The platform's answer was cut off or did not go on within its bounds.", e);
        }
    }

    private (bool Ended, SettledDocument? Document) Line(string? text)
    {
        using var line = ParsedLine(text);
        var root = line.RootElement;
        PlatformAnswer.RequireSchemaVersion(root, DocumentResponse.CurrentSchemaVersion);
        if (root.TryGetProperty("end", out _))
        {
            RequireEnd(DocumentShape.Strict<DocumentsEnd>(line, PlatformDocuments.GetDocuments, "end"));
            return (true, null);
        }
        if (root.TryGetProperty("waiting", out _))
        {
            RequireHeartbeat(DocumentShape.Strict<DocumentsWaiting>(line, PlatformDocuments.GetDocuments, "waiting"));
            return (false, null);
        }
        return (false, Settled(line));
    }

    private void RequireEnd(DocumentsEnd end)
    {
        if (!end.End || end.Complete != (end.Pending.Count == 0)) throw new InvalidDataException("The platform's last line contradicts itself: its end or its complete is not what its pending says.");
        if (end.Pending.Count != end.Pending.Distinct(StringComparer.Ordinal).Count()
            || end.Pending.Any(id => !asked.Contains(id) || yielded.Contains(id)) || end.Pending.Count + yielded.Count != asked.Count)
            throw new InvalidDataException("The platform's last line does not name every document asked for and not answered.");
    }

    private void RequireHeartbeat(DocumentsWaiting beat)
    {
        if (beat.Waiting.Any(id => !asked.Contains(id) || yielded.Contains(id)))
            throw new InvalidDataException("The platform's heartbeat names a document not asked for or already answered.");
    }

    private SettledDocument Settled(JsonDocument line)
    {
        var root = line.RootElement;
        if (!root.TryGetProperty("documentId", out var id) || id.ValueKind != JsonValueKind.String) throw DocumentShape.Lacks("documentId");
        var documentId = id.GetString()!;
        if (!asked.Contains(documentId)) throw new InvalidDataException("The platform answered with another document than the one asked for.");
        if (!yielded.Add(documentId)) throw new InvalidDataException("The platform answered a document twice.");
        var asId = DocumentId.Parse(documentId);
        if (!root.TryGetProperty("document", out var document)) throw DocumentShape.Lacks("document");
        if (document.ValueKind != JsonValueKind.Null) DocumentShape.Shape(document, asId, DocumentShape.Missing);
        var read = DocumentShape.Strict<DocumentLine>(line, PlatformDocuments.GetDocuments, "document");
        if (read.Document is { Status: DocumentStatus.Pending }) throw new InvalidDataException("The platform answered a document still PENDING as settled.");
        return new(asId, read.Document is { } settled ? DocumentAnswers.Checked(settled, asId, knownCode) : null);
    }

    private static JsonDocument ParsedLine(string? text)
    {
        if (text is null) throw new PlatformUnavailableException("The platform's answer ended before its last line.");
        try
        {
            return JsonDocument.Parse(text);
        }
        catch (JsonException e)
        {
            throw new PlatformUnavailableException("Something other than the platform answered: a line of the answer does not parse as JSON.", e);
        }
    }
}
