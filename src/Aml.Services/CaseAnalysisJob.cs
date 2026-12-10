using System.Text.Json;
using Aml.Contracts;
using Aml.Core.Cases;
using Aml.Services.Ports;

namespace Aml.Services;

public sealed record BatchItemRequest(string SubjectRef, string TriggerEventId, IReadOnlyDictionary<string, string> Files, IReadOnlyList<string>? PageIds = null,
    bool SearchList = false, IReadOnlyList<string?>? PageUrls = null);

/// <summary>Null for unusable input (INVALID_INPUT); anything else it throws is a fault.</summary>
public delegate CaseInput? CaseFilesReader(IReadOnlyDictionary<string, string> files);

/// <summary>An ANALYZE_CASE job's payload and files read; <see cref="Refusal"/> is the code it dead-letters with at once.</summary>
public sealed record CaseJobReading(BatchItemRequest? Item, CaseInput? Input, string? Refusal);

/// <summary>The ANALYZE_CASE job: one Case's first analysis, run by the job worker.</summary>
public sealed class CaseAnalysisJob(CaseService cases, CaseFilesReader read, CasePagesService? casePages = null)
{
    public const string AnalyzeCase = "ANALYZE_CASE";

    /// <summary>The trigger's length goes first, so a ':' inside a ref cannot give two (trigger, subject) items one key.</summary>
    public static string IdempotencyKey(BatchItemRequest item) => $"{AnalyzeCase}:{item.TriggerEventId.Length}:{item.TriggerEventId}:{item.SubjectRef}";

    /// <summary>One job per item, all under <paramref name="batchId"/>.</summary>
    public static IReadOnlyList<NewJob> Jobs(string batchId, IEnumerable<BatchItemRequest> items) =>
        [.. items.Select(item => new NewJob(Guid.CreateVersion7().ToString(), AnalyzeCase, batchId, IdempotencyKey(item), JsonSerializer.Serialize(item, CaseJson.Options)))];

    /// <summary>Unusable files are refused: retrying them cannot help. What the reader throws is its own fault, not the
    /// files', and is not caught.</summary>
    public CaseJobReading Read(string payload)
    {
        if (ReadPayload(payload) is not { SubjectRef: not null, TriggerEventId: not null, Files: not null } item) return new(null, null, BatchService.InvalidPayload);
        return read(item.Files) is { } input ? new(item, input, null) : new(item, null, BatchService.InvalidInput);
    }

    private static BatchItemRequest? ReadPayload(string payload)
    {
        try
        {
            return JsonSerializer.Deserialize<BatchItemRequest>(payload, CaseJson.Options);
        }
        catch (Exception e) when (e is JsonException or ArgumentNullException or NotSupportedException)
        {
            return null;
        }
    }

    public async Task<(string CaseId, int Revision)> RunAsync(CaseJobReading reading, Func<Task> beforeWrite, string jobId, bool lastAttempt, CancellationToken ct)
    {
        var (item, input) = (reading.Item!, reading.Input!);
        var record = await cases.CreateAsync(item.SubjectRef, item.TriggerEventId, input, ct, item.Files, beforeWrite, jobId, lastAttempt).ConfigureAwait(false);
        // Queued once: a re-run of this job after a lost write queues none.
        if (casePages is not null) await casePages.QueueAsync(record.CaseId, item.Files, ct).ConfigureAwait(false);
        return (record.CaseId, record.CurrentRevision);
    }
}

public static class CaseBatches
{
    /// <summary>The items queued as one batch of ANALYZE_CASE jobs.</summary>
    public static Task<BatchSubmitted> SubmitAsync(this BatchService batch, IReadOnlyList<BatchItemRequest> items, CancellationToken ct) =>
        batch.SubmitAsync(batchId => CaseAnalysisJob.Jobs(batchId, items), ct);
}
