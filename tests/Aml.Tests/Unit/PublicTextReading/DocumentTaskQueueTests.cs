using System.Text;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Services.Ports;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(DocumentTaskQueue))]
public sealed class DocumentTaskQueueTests
{
    private static readonly DocumentQueueSettings Queue = new("project-1", "asia-east1", "pages", "judgments", new Uri("https://acquisition.example.test/"), "tasks@project-1.iam.gserviceaccount.com");

    [Fact]
    public async Task A_task_carries_the_ids_and_the_token_s_audience_and_a_name_taken_is_no_second_task()
    {
        using var cloud = new CloudStandIn(new ManualTimeProvider(DateTimeOffset.UnixEpoch));
        var queue = new DocumentTaskQueue(cloud.Api(), Queue);
        var documentId = DocumentId.Of("https://news.example.test/a/1");
        var order = new DocumentTaskOrder(documentId, 1001);

        Assert.True(await queue.CreateAsync(order, TestContext.Current.CancellationToken));
        Assert.False(await queue.CreateAsync(order, TestContext.Current.CancellationToken));
        Assert.True(await queue.CreateAsync(order with { Marker = 1002 }, TestContext.Current.CancellationToken));

        var (name, task) = cloud.Tasks.First();
        var request = task.GetProperty("httpRequest");
        Assert.Equal($"projects/project-1/locations/asia-east1/queues/pages/tasks/{documentId}-1001", name);
        Assert.Equal(("600s", "https://acquisition.example.test/internal/tasks/document", "POST", "application/json"), (task.GetProperty("dispatchDeadline").GetString(),
            request.GetProperty("url").GetString(), request.GetProperty("httpMethod").GetString(), request.GetProperty("headers").GetProperty("Content-Type").GetString()));
        Assert.Equal(("tasks@project-1.iam.gserviceaccount.com", "https://acquisition.example.test"), (request.GetProperty("oidcToken").GetProperty("serviceAccountEmail").GetString(),
            request.GetProperty("oidcToken").GetProperty("audience").GetString()));
        Assert.Equal($$"""{"documentId":"{{documentId}}","marker":1001,"judgment":false}""", Encoding.UTF8.GetString(request.GetProperty("body").GetBytesFromBase64()));

        Assert.True(await queue.CreateAsync(order with { Judgment = true }, TestContext.Current.CancellationToken));
        Assert.Equal($"projects/project-1/locations/asia-east1/queues/judgments/tasks/{documentId}-1001", cloud.Tasks.Last().Key);
    }
}
