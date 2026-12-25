using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Platform;

namespace Aml.Infra.PublicTextReading.Platform;

internal static class DocumentStream
{
    public static async IAsyncEnumerable<SettledDocument> DocumentsAsync(HttpResponseMessage response, HashSet<string> asked, CancellationTokenSource idle,
        Func<string, string, bool> knownCode, CancellationToken bounded, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        using var reader = new StreamReader(await ReadingAsync(() => response.Content.ReadAsStreamAsync(bounded), ct).ConfigureAwait(false), System.Text.Encoding.UTF8);
        var documents = LinesAsync(reader, asked, idle, knownCode, bounded, ct).TakeWhile(line => !line.Ended).Where(line => line.Document is not null).Select(line => line.Document!);
        await foreach (var document in documents.ConfigureAwait(false))
            yield return document;
    }

    private static async IAsyncEnumerable<(bool Ended, SettledDocument? Document)> LinesAsync(StreamReader reader, HashSet<string> asked, CancellationTokenSource idle,
        Func<string, string, bool> knownCode, CancellationToken bounded, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var yielded = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            idle.CancelAfter(PlatformDocuments.IdleBound);
            var text = await ReadingAsync(() => reader.ReadLineAsync(bounded).AsTask(), ct).ConfigureAwait(false);
            idle.CancelAfter(Timeout.InfiniteTimeSpan);
            yield return Line(text, asked, yielded, knownCode);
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

    private static (bool Ended, SettledDocument? Document) Line(string? text, HashSet<string> asked, HashSet<string> yielded, Func<string, string, bool> knownCode)
    {
        using var line = ParsedLine(text);
        var root = line.RootElement;
        PlatformAnswer.RequireSchemaVersion(root, DocumentResponse.CurrentSchemaVersion);
        if (root.TryGetProperty("end", out _))
        {
            RequireEnd(DocumentShape.Strict<DocumentsEnd>(line, PlatformDocuments.GetDocuments, "end"), asked, yielded);
            return (true, null);
        }
        if (root.TryGetProperty("waiting", out _))
        {
            RequireHeartbeat(DocumentShape.Strict<DocumentsWaiting>(line, PlatformDocuments.GetDocuments, "waiting"), asked, yielded);
            return (false, null);
        }
        return (false, Settled(line, asked, yielded, knownCode));
    }

    private static void RequireEnd(DocumentsEnd end, HashSet<string> asked, HashSet<string> yielded)
    {
        if (!end.End || end.Complete != (end.Pending.Count == 0)) throw new InvalidDataException("The platform's last line contradicts itself: its end or its complete is not what its pending says.");
        if (end.Pending.Count != end.Pending.Distinct(StringComparer.Ordinal).Count()
            || end.Pending.Any(id => !asked.Contains(id) || yielded.Contains(id)) || end.Pending.Count + yielded.Count != asked.Count)
            throw new InvalidDataException("The platform's last line does not name every document asked for and not answered.");
    }

    private static void RequireHeartbeat(DocumentsWaiting beat, HashSet<string> asked, HashSet<string> yielded)
    {
        if (beat.Waiting.Any(id => !asked.Contains(id) || yielded.Contains(id)))
            throw new InvalidDataException("The platform's heartbeat names a document not asked for or already answered.");
    }

    private static SettledDocument Settled(JsonDocument line, HashSet<string> asked, HashSet<string> yielded, Func<string, string, bool> knownCode)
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
        return new(asId, read.Document is { } settled ? DocumentAnswers.Checked(settled, asId, "$.document", knownCode) : null);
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
