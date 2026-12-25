using Aml.Hosting.PublicTextReading;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Fetch;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(CloudDocumentSettings), typeof(CloudDocumentsConfiguration), typeof(DocumentTaskQueue))]
public class CloudDocumentSettingsTests
{
    private static Dictionary<string, string?> Good => new(StringComparer.Ordinal)
    {
        ["Project"] = "project-1",
        ["Location"] = "asia-east1",
        ["Bucket"] = "project-1-aml-documents",
        ["Tasks:Queue"] = "pages",
        ["Tasks:JudgmentQueue"] = "judgments",
        ["Tasks:Url"] = "https://acquisition.example.test",
        ["Tasks:ServiceAccount"] = "tasks@project-1.iam.gserviceaccount.com",
        ["Tasks:MaxAttempts"] = "5",
    };

    private static readonly string[] QueueKeys = ["Tasks:Queue", "Tasks:JudgmentQueue", "Tasks:Url", "Tasks:ServiceAccount"];

    private static readonly DocumentQueueSettings Queue = new("project-1", "asia-east1", "pages", "judgments", new Uri("https://acquisition.example.test/"), "tasks@project-1.iam.gserviceaccount.com");

    private static CloudDocumentSettings? Read(params string[] without)
    {
        var settings = Good;
        foreach (var key in without) settings.Remove(key);
        return CloudDocumentSettings.Read(settings.GetValueOrDefault);
    }

    [Fact]
    public void Each_service_s_settings_are_read_as_far_as_it_has_them()
    {
        Assert.Equal(new CloudDocumentSettings("project-1-aml-documents", Queue, 5), Read());
        Assert.Equal(new CloudDocumentSettings("project-1-aml-documents", null, 5), Read(QueueKeys));
        Assert.Equal(new CloudDocumentSettings("project-1-aml-documents"), Read([.. QueueKeys, "Tasks:MaxAttempts"]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Without_a_bucket_nothing_is_read(string? bucket)
    {
        var settings = Good;
        (settings["Bucket"], settings["Project"]) = (bucket, "Not A Project");
        Assert.Null(CloudDocumentSettings.Read(settings.GetValueOrDefault));
    }

    [Theory]
    [InlineData("Bucket", "Bad/Secret")]
    [InlineData("Bucket", "ab\n")]
    [InlineData("Project", null)]
    [InlineData("Project", "p/Secret")]
    [InlineData("Location", null)]
    [InlineData("Location", "Secret")]
    [InlineData("Tasks:Queue", null)]
    [InlineData("Tasks:Queue", "a/Secret")]
    [InlineData("Tasks:JudgmentQueue", null)]
    [InlineData("Tasks:JudgmentQueue", "a/Secret")]
    [InlineData("Tasks:Url", null)]
    [InlineData("Tasks:Url", "http://acquisition.example.test")]
    [InlineData("Tasks:Url", "https://Secret@acquisition.example.test")]
    [InlineData("Tasks:Url", "https://acquisition.example.test/Secret")]
    [InlineData("Tasks:Url", "https://acquisition.example.test/?Secret")]
    [InlineData("Tasks:Url", "https://acquisition.example.test/#Secret")]
    [InlineData("Tasks:ServiceAccount", null)]
    [InlineData("Tasks:ServiceAccount", "Secret@example.test")]
    [InlineData("Tasks:MaxAttempts", "0")]
    [InlineData("Tasks:MaxAttempts", "101")]
    [InlineData("Tasks:MaxAttempts", "Secret")]
    public void A_bad_setting_stops_the_start_naming_the_setting_and_not_its_value(string key, string? value)
    {
        var settings = Good;
        settings[key] = value;

        var thrown = Assert.Throws<InvalidOperationException>(() => CloudDocumentSettings.Read(settings.GetValueOrDefault));

        Assert.StartsWith($"GoogleCloud:{key} ", thrown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret", thrown.Message, StringComparison.Ordinal);
    }

    private sealed class NoTokens : IGoogleTokens
    {
        public Task<string> AccessAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<string> IdentityAsync(string audience, CancellationToken ct) => throw new NotSupportedException();
    }

    private static (ServiceCollection Services, CloudDocumentSettings? Settings) Compose(params string[] without)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(Good.Where(s => !without.Contains(s.Key)).ToDictionary(s => "GoogleCloud:" + s.Key, s => s.Value)).Build();
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IGoogleTokens, NoTokens>();
        services.AddSingleton(sp => new GoogleApi(new HttpClient(), sp.GetRequiredService<IGoogleTokens>(), TimeProvider.System));
        return (services, services.AddCloudDocuments(configuration));
    }

    [Fact]
    public void Each_service_is_composed_of_the_settings_it_has()
    {
        var (reads, _) = Compose([.. QueueKeys, "Tasks:MaxAttempts", "Project", "Location"]);
        using (var host = reads.BuildServiceProvider())
        {
            Assert.Same(host.GetRequiredService<IDocumentStore>(), host.GetRequiredService<IDocumentTasks>());
            Assert.IsType<BucketSiteTurns>(host.GetRequiredService<ISiteTurns>());
        }

        var (submits, settings) = Compose();
        submits.AddCloudDocumentSweep(settings!);
        using (var host = submits.BuildServiceProvider()) Assert.NotNull(host.GetRequiredService<DocumentSweeper>());

        var (works, noQueue) = Compose(QueueKeys);
        works.AddSingleton<IWebPages>(new FakeWebPages((_, _) => throw new NotSupportedException()));
        works.AddSingleton<DocumentReader>().AddSingleton<PageFetcher>().AddSingleton<IFactStore, NoFacts>();
        works.AddCloudDocumentWork(noQueue!, new BatchOptions());
        using (var host = works.BuildServiceProvider()) Assert.NotNull(host.GetRequiredService<DocumentWork>());
    }

    private sealed class NoFacts : IFactStore
    {
        public Task AppendAsync(Aml.Core.PublicTextReading.Documents.DocumentRecord document, DateTimeOffset readAt, CancellationToken ct) => throw new NotSupportedException();
        public Task RemoveAsync(Aml.Core.PublicTextReading.Documents.DocumentRecord document, DateTimeOffset removedAt, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public void A_service_without_what_its_part_needs_does_not_start()
    {
        var (services, settings) = Compose([.. QueueKeys, "Tasks:MaxAttempts"]);

        Assert.Contains("GoogleCloud:Tasks:Queue", Assert.Throws<InvalidOperationException>(() => services.AddCloudDocumentSweep(settings!)).Message, StringComparison.Ordinal);
        Assert.Contains("GoogleCloud:Tasks:MaxAttempts", Assert.Throws<InvalidOperationException>(() => services.AddCloudDocumentWork(settings!, new BatchOptions())).Message, StringComparison.Ordinal);
        Assert.Contains("GoogleCloud:Bucket", Assert.Throws<InvalidOperationException>(() => Compose("Bucket")).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(570, true)]
    [InlineData(571, false)]
    [InlineData(0, false)]
    public void An_attempt_must_end_before_the_queue_stops_waiting_for_it(int seconds, bool taken)
    {
        var (services, settings) = Compose();
        var start = Record.Exception(() => services.AddCloudDocumentWork(settings!, new BatchOptions { Timeout = TimeSpan.FromSeconds(seconds) }));
        Assert.Equal(taken, start is null);
    }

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
        Assert.Equal($$"""{"documentId":"{{documentId}}","marker":1001,"judgment":false}""", System.Text.Encoding.UTF8.GetString(request.GetProperty("body").GetBytesFromBase64()));

        Assert.True(await queue.CreateAsync(order with { Judgment = true }, TestContext.Current.CancellationToken));
        Assert.Equal($"projects/project-1/locations/asia-east1/queues/judgments/tasks/{documentId}-1001", cloud.Tasks.Last().Key);
    }
}
