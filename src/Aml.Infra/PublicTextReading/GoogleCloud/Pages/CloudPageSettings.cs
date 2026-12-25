using System.Globalization;
using System.Text.RegularExpressions;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Pages;

/// <summary>cloud-platform.md#settings, as much of them as this service has: every one the bucket, the one that receives URLs the
/// queue, the one that does a task's work the queue's number of attempts, by which it knows its last.</summary>
public sealed partial record CloudPageSettings(string Bucket, PageQueueSettings? Queue = null, int? MaxAttempts = null)
{
    /// <summary>Null when no bucket is set: the pages are in the database file. A bad setting stops the start, its value never in
    /// the message.</summary>
    /// <param name="setting">The value under GoogleCloud: of the key given.</param>
    public static CloudPageSettings? Read(Func<string, string?> setting) =>
        string.IsNullOrWhiteSpace(setting("Bucket")) ? null : new CloudPageSettings(Checked(setting, "Bucket", BucketName()), ReadQueue(setting), ReadAttempts(setting));

    private static PageQueueSettings? ReadQueue(Func<string, string?> setting)
    {
        if (string.IsNullOrWhiteSpace(setting("Tasks:Queue") + setting("Tasks:JudgmentQueue") + setting("Tasks:Url") + setting("Tasks:ServiceAccount"))) return null;
        if (!Uri.TryCreate(setting("Tasks:Url"), UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length > 0 || url.PathAndQuery != "/" || url.Fragment.Length > 0)
            throw new InvalidOperationException("GoogleCloud:Tasks:Url must be the service's https root, without user info, path, query or fragment.");
        return new PageQueueSettings(Checked(setting, "Project", ProjectId()), Checked(setting, "Location", Region()), Checked(setting, "Tasks:Queue", QueueName()),
            Checked(setting, "Tasks:JudgmentQueue", QueueName()), url, Checked(setting, "Tasks:ServiceAccount", ServiceAccount()));
    }

    private static int? ReadAttempts(Func<string, string?> setting)
    {
        if (string.IsNullOrWhiteSpace(setting("Tasks:MaxAttempts"))) return null;
        return int.TryParse(setting("Tasks:MaxAttempts"), NumberStyles.None, CultureInfo.InvariantCulture, out var attempts) && attempts is >= 1 and <= 100 ? attempts
            : throw new InvalidOperationException("GoogleCloud:Tasks:MaxAttempts must be the queue's own number of attempts, 1 to 100.");
    }

    private static string Checked(Func<string, string?> setting, string key, Regex shape) =>
        setting(key) is { } value && shape.IsMatch(value) ? value : throw new InvalidOperationException($"GoogleCloud:{key} is not set, or not of the shape its name has.");

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9._-]{1,220}[a-z0-9]\z")]
    private static partial Regex BucketName();

    [GeneratedRegex(@"\A[a-z][a-z0-9-]{4,28}[a-z0-9]\z")]
    private static partial Regex ProjectId();

    [GeneratedRegex(@"\A[a-z]+-[a-z]+[0-9]+\z")]
    private static partial Regex Region();

    [GeneratedRegex(@"\A[A-Za-z0-9-]{1,100}\z")]
    private static partial Regex QueueName();

    [GeneratedRegex(@"\A[a-z0-9-]+@[a-z0-9.-]+\.gserviceaccount\.com\z")]
    private static partial Regex ServiceAccount();
}

/// <param name="JudgmentQueue">The court judgments' own: their source is open a few hours a day, so they wait longer and never before a page.</param>
/// <param name="Url">The root of the service that does the work, also the audience of its token.</param>
/// <param name="ServiceAccount">The identity the tasks carry.</param>
public sealed record PageQueueSettings(string Project, string Location, string Queue, string JudgmentQueue, Uri Url, string ServiceAccount)
{
    /// <summary>How long the queue waits for one attempt's answer: the request timeout of the service that does the work.</summary>
    public static readonly TimeSpan DispatchDeadline = TimeSpan.FromMinutes(10);
}
