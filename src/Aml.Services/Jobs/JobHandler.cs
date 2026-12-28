using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Jobs;

public static class JobTypes
{
    public const string AnalyzeCase = "ANALYZE_CASE";
    public const string AdvanceCase = "ADVANCE_CASE";
    public const string FetchPage = "FETCH_PAGE";
    public const string SearchWeb = "SEARCH_WEB";
    public const string PinCaseDocuments = "PIN_CASE_DOCUMENTS";
    public const string LookUpJudgments = "LOOK_UP_JUDGMENTS";
}

public sealed record JobAttempt(JobId JobId, string Payload, bool LastAttempt, DateTimeOffset Due, Func<Task> BeforeWrite, string LeaseOwner);

public abstract record JobOutcome
{
    public const string InvalidPayload = "INVALID_PAYLOAD";
    public const string Timeout = "TIMEOUT";
    public const string LeaseExpired = "LEASE_EXPIRED";
    public const string ReleaseLimit = "RELEASE_LIMIT";
    public const string JobNotOnThisHost = "JOB_NOT_ON_THIS_HOST";

    public static string ExceptionCode(Exception e) => "EXCEPTION:" + ((e as AggregateException)?.InnerException ?? e).GetType().Name;

    private JobOutcome() { }

    public sealed record Done(int? Revision = null) : JobOutcome;

    public sealed record DoneWithItsRevision(int Revision) : JobOutcome;

    public sealed record DeadLetter(string Code) : JobOutcome;

    public sealed record Retry(string Code) : JobOutcome;

    public sealed record Defer(string Code, TimeSpan? Pause = null) : JobOutcome;
}

public interface IJobHandler
{
    string JobType { get; }

    Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct);

    JobOutcome? Outcome(Exception e) => null;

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
