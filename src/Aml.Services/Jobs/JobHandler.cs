using System.Text.Json;
using Aml.Contracts.Json;

namespace Aml.Services.Jobs;

/// <summary>The job table's types; each is run by its owner's <see cref="IJobHandler"/>, on the hosts that register it.</summary>
public static class JobTypes
{
    public const string AnalyzeCase = "ANALYZE_CASE";
    public const string FetchPage = "FETCH_PAGE";
    public const string SearchWeb = "SEARCH_WEB";
    public const string PinCasePages = "PIN_CASE_PAGES";

    public static readonly IReadOnlySet<string> All = new HashSet<string>([AnalyzeCase, FetchPage, SearchWeb, PinCasePages], StringComparer.Ordinal);
}

/// <summary>Due: when Batch:Timeout passes. BeforeWrite renews the lease, so an attempt that lost it writes nothing.</summary>
public sealed record JobAttempt(string JobId, string Payload, bool LastAttempt, DateTimeOffset Due, Func<Task> BeforeWrite);

/// <summary>What one attempt came to (pipeline-api-and-batch.md#job-handlers): Done; DeadLetter, since running it again cannot
/// help; Retry, the attempt spent; Defer, not ready yet, the attempt given back, after Batch:RetryDelay or the back-off.</summary>
public abstract record JobOutcome
{
    private JobOutcome() { }

    public sealed record Done(string? CaseId = null, int? Revision = null) : JobOutcome;

    public sealed record DeadLetter(string Code) : JobOutcome;

    public sealed record Retry(string Code) : JobOutcome;

    public sealed record Defer(string Code, bool Backoff) : JobOutcome;
}

public interface IJobHandler
{
    string JobType { get; }

    Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct);

    /// <summary>The outcome an exception of this owner's means; null leaves it to the dispatcher.</summary>
    JobOutcome? Outcome(Exception e) => null;

    /// <summary>Run before each claim; a warning to log, or null.</summary>
    Task<string?> UpkeepAsync(CancellationToken ct) => Task.FromResult<string?>(null);
}

public static class JobPayload
{
    public static T? Read<T>(string payload) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(payload, CaseJson.Options);
        }
        catch (Exception e) when (e is JsonException or ArgumentNullException or NotSupportedException)
        {
            return null;
        }
    }
}
