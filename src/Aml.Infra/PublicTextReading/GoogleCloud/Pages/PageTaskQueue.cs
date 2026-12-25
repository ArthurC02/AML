using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Infra.GoogleCloud;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Pages;

/// <summary>Cloud Tasks' REST API: one task a piece of a page's work, which its marker names.</summary>
internal sealed class PageTaskQueue(GoogleApi api, PageQueueSettings settings)
{
    /// <summary>Under <see cref="PageQueueSettings.Url"/>.</summary>
    public const string Path = "/internal/tasks/page";

    /// <summary>False when the work's task was made before: its name stays taken up to 24 hours after it ended.</summary>
    public async Task<bool> CreateAsync(PageTaskOrder order, CancellationToken ct)
    {
        var queue = $"projects/{settings.Project}/locations/{settings.Location}/queues/{(order.Judgment ? settings.JudgmentQueue : settings.Queue)}";
        var root = settings.Url.GetLeftPart(UriPartial.Authority);
        var body = new
        {
            task = new
            {
                name = $"{queue}/tasks/{order.PageId}-{order.Marker.ToString(CultureInfo.InvariantCulture)}",
                dispatchDeadline = $"{PageQueueSettings.DispatchDeadline.TotalSeconds.ToString(CultureInfo.InvariantCulture)}s",
                httpRequest = new
                {
                    url = root + Path,
                    httpMethod = "POST",
                    headers = new Dictionary<string, string> { ["Content-Type"] = "application/json" },
                    body = JsonSerializer.SerializeToUtf8Bytes(order, AmlJson.Options), // bytes are written as base64, as the API takes them
                    oidcToken = new { serviceAccountEmail = settings.ServiceAccount, audience = root },
                },
            },
        };
        using var answer = await api.SendAsync(() => new HttpRequestMessage(HttpMethod.Post, $"https://cloudtasks.googleapis.com/v2/{queue}/tasks") { Content = JsonContent.Create(body) },
            ct, HttpStatusCode.Conflict).ConfigureAwait(false);
        return answer.StatusCode != HttpStatusCode.Conflict;
    }
}
