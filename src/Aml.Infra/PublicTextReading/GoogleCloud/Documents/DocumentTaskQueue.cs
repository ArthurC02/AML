using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Infra.GoogleCloud;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Documents;

internal sealed class DocumentTaskQueue(GoogleApi api, DocumentQueueSettings settings)
{
    public const string Path = "/internal/tasks/document";

    public async Task<bool> CreateAsync(DocumentTaskOrder order, CancellationToken ct)
    {
        var queue = $"projects/{settings.Project}/locations/{settings.Location}/queues/{(order.Judgment ? settings.JudgmentQueue : settings.Queue)}";
        var root = settings.Url.GetLeftPart(UriPartial.Authority);
        var body = new
        {
            task = new
            {
                name = $"{queue}/tasks/{order.DocumentId}-{order.Marker.ToString(CultureInfo.InvariantCulture)}",
                dispatchDeadline = $"{DocumentQueueSettings.DispatchDeadline.TotalSeconds.ToString(CultureInfo.InvariantCulture)}s",
                httpRequest = new
                {
                    url = root + Path,
                    httpMethod = "POST",
                    headers = new Dictionary<string, string> { ["Content-Type"] = "application/json" },
                    body = JsonSerializer.SerializeToUtf8Bytes(order, AmlJson.Options),
                    oidcToken = new { serviceAccountEmail = settings.ServiceAccount, audience = root },
                },
            },
        };
        using var answer = await api.SendAsync(() => new HttpRequestMessage(HttpMethod.Post, $"https://cloudtasks.googleapis.com/v2/{queue}/tasks") { Content = JsonContent.Create(body) },
            ct, HttpStatusCode.Conflict).ConfigureAwait(false);
        return answer.StatusCode != HttpStatusCode.Conflict;
    }
}
