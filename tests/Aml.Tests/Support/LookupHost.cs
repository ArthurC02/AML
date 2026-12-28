extern alias platform;

using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Serialization;
using Aml.Core.PublicTextReading.Documents;
using Aml.Hosting.Host;
using Aml.Hosting.PublicTextReading;
using Aml.Infra.GoogleCloud;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using platform::Aml.Platform.Host;
using platform::Aml.Platform.PublicTextReading;

namespace Aml.Tests;

internal sealed class LookupHost : IAsyncDisposable
{
    private readonly WebApplication _app;

    private LookupHost(WebApplication app, TableStub tables, CloudStandIn objects, ConcurrentQueue<string> sent) => (_app, Tables, Objects, Sent) = (app, tables, objects, sent);

    public TableStub Tables { get; }

    public CloudStandIn Objects { get; }

    public ConcurrentQueue<string> Sent { get; }

    public HttpClient Client() => _app.Urls.FirstOrDefault() is { } url ? new HttpClient { BaseAddress = new Uri(url) } : _app.GetTestClient();

    public static async Task<LookupHost> StartAsync(IReadOnlyList<DocumentRecord> documents, bool loaded = true, ILoggerProvider? log = null, bool onPort = false, bool collected = true, int notRead = 0)
    {
        var clock = TimeProvider.System;
        var (tables, objects, sent) = (new TableStub(), new CloudStandIn(clock), new ConcurrentQueue<string>());
        foreach (var document in documents) await KeepAsync(objects, document);
        tables.Hold([.. documents]);
        if (!loaded) tables.Instead = _ => new HttpResponseMessage(HttpStatusCode.Forbidden);

        var builder = PlatformBuilder(log, onPort);
        builder.Services.AddSingleton<IGoogleTokens>(tables);
        builder.Services.AddSingleton(new GoogleApi(new HttpClient(new Cloud(tables, objects, sent)), tables, clock));
        builder.Services.AddCloudDocuments(builder.Configuration);
        builder.Services.AddSingleton<IJudgmentProgress>(new StoredCoverage(collected ? DocumentLookups.Collected with { NotRead = notRead } : null));
        builder.Services.AddPersonLookup(builder.Configuration);
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);
        var app = builder.Build();
        app.UseRequestLine();
        app.UseProblemAnswers();
        app.MapLookups();
        await app.StartAsync();
        return new(app, tables, objects, sent);
    }

    private static WebApplicationBuilder PlatformBuilder(ILoggerProvider? log, bool onPort)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        if (onPort) builder.WebHost.UseSetting("urls", "http://127.0.0.1:0");
        else builder.WebHost.UseTestServer();
        builder.AddHostDefaults(new("aml-platform", PlatformProblemTexts.Of, KnowsRequestsById: true));
        builder.Logging.SetMinimumLevel(log is null ? LogLevel.Warning : LogLevel.Trace);
        if (log is not null) builder.Logging.AddProvider(log);
        foreach (var (key, value) in new[] { ("Project", "aml-public"), ("Dataset", "aml_public"), ("Location", "asia-east1"), ("Bucket", "bucket-1") })
            builder.Configuration[$"GoogleCloud:{key}"] = value;
        return builder;
    }

    private static async Task KeepAsync(CloudStandIn objects, DocumentRecord document)
    {
        var receipt = new DocumentReceipt(document.DocumentId, document.Url, DocumentStatus.Pending, document.RequestedAt);
        var job = PageFetcher.Job(receipt);
        await objects.Store().QueueAsync([(receipt, job)], transient: false, CancellationToken.None);
        Assert.True(await objects.WorkStore().SaveAsync(new(document, job.JobId, job.BatchId), CancellationToken.None));
    }

    private sealed class Cloud(TableStub tables, CloudStandIn objects, ConcurrentQueue<string> sent) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _tables = new(tables, disposeHandler: false), _objects = new(objects, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            sent.Enqueue($"{request.Method} {Uri.UnescapeDataString(request.RequestUri!.AbsoluteUri)} {Uri.UnescapeDataString(request.Headers.ToString())} {body}");
            return await (request.RequestUri.Host == "bigquery.googleapis.com" ? _tables : _objects).SendAsync(request, cancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        Tables.Dispose();
        Objects.Dispose();
    }
}
