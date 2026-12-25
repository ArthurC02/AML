using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Jobs;

/// <summary>The job table's types; each is run by its owner's <see cref="IJobHandler"/>, on the hosts that register it.</summary>
public static class JobTypes
{
    public const string AnalyzeCase = "ANALYZE_CASE";
    public const string FetchPage = "FETCH_PAGE";
    public const string SearchWeb = "SEARCH_WEB";
    public const string PinCasePages = "PIN_CASE_PAGES";
    public const string LookUpJudgments = "LOOK_UP_JUDGMENTS";

    public static readonly IReadOnlySet<string> All = new HashSet<string>([AnalyzeCase, FetchPage, SearchWeb, PinCasePages, LookUpJudgments], StringComparer.Ordinal);
}

/// <summary>Due: when Batch:Timeout passes. BeforeWrite renews the lease, so an attempt that lost it writes nothing and sends no paid query.</summary>
public sealed record JobAttempt(JobId JobId, string Payload, bool LastAttempt, DateTimeOffset Due, Func<Task> BeforeWrite, string LeaseOwner);

/// <summary>What one attempt came to (pipeline-api-and-batch.md#job-handlers): Done; DeadLetter, since running it again cannot
/// help; Retry, the attempt spent; Defer, not ready yet, the attempt given back, after Batch:RetryDelay or the back-off.</summary>
public abstract record JobOutcome
{
    public const string InvalidPayload = "INVALID_PAYLOAD";
    public const string Timeout = "TIMEOUT";
    public const string LeaseExpired = "LEASE_EXPIRED"; // written by the job store when it reclaims an expired lease
    public const string ReleaseLimit = "RELEASE_LIMIT"; // written by the job store when a job interrupted past Batch:MaxReleases spends its attempts
    public const string JobNotOnThisHost = "JOB_NOT_ON_THIS_HOST"; // a job type this host does not run (a FETCH_PAGE left on the bank host after the switch to Platform:Url)

    public static string ExceptionCode(Exception e) => "EXCEPTION:" + e.GetType().Name;

    private JobOutcome() { }

    public sealed record Done(CaseId? CaseId = null, int? Revision = null) : JobOutcome;

    public sealed record DeadLetter(string Code) : JobOutcome;

    public sealed record Retry(string Code) : JobOutcome;

    public sealed record Defer(string Code, bool Backoff) : JobOutcome;
}

public interface IJobHandler
{
    string JobType { get; }

    Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct);

    /// <summary>The outcome an exception of this owner's means; null leaves it to the job table's own reading of the exception.</summary>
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
            return JsonSerializer.Deserialize<T>(payload, AmlJson.Options);
        }
        catch (Exception e) when (e is JsonException or ArgumentNullException or NotSupportedException)
        {
            return null;
        }
    }
}
