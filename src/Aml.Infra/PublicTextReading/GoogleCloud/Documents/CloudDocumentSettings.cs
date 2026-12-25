using System.Globalization;
using System.Text.RegularExpressions;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Documents;

public sealed partial record CloudDocumentSettings(string Bucket, DocumentQueueSettings? Queue = null, int? MaxAttempts = null)
{
    public static CloudDocumentSettings? Read(Func<string, string?> setting) =>
        string.IsNullOrWhiteSpace(setting("Bucket")) ? null : new CloudDocumentSettings(Checked(setting, "Bucket", BucketName()), ReadQueue(setting), ReadAttempts(setting));

    private static DocumentQueueSettings? ReadQueue(Func<string, string?> setting)
    {
        if (string.IsNullOrWhiteSpace(setting("Tasks:Queue") + setting("Tasks:JudgmentQueue") + setting("Tasks:Url") + setting("Tasks:ServiceAccount"))) return null;
        if (!Uri.TryCreate(setting("Tasks:Url"), UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length > 0 || url.PathAndQuery != "/" || url.Fragment.Length > 0)
            throw new InvalidOperationException("GoogleCloud:Tasks:Url must be the service's https root, without user info, path, query or fragment.");
        return new DocumentQueueSettings(Checked(setting, "Project", ProjectId()), Checked(setting, "Location", Region()), Checked(setting, "Tasks:Queue", QueueName()),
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

public sealed record DocumentQueueSettings(string Project, string Location, string Queue, string JudgmentQueue, Uri Url, string ServiceAccount)
{
    public static readonly TimeSpan DispatchDeadline = TimeSpan.FromMinutes(10);
}
