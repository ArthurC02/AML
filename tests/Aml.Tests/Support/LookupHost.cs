extern alias platform;

using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Aml.Core.PublicTextReading.Pages;
using Aml.Hosting.Host;
using Aml.Hosting.PublicTextReading;
using Aml.Infra.GoogleCloud;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using platform::Aml.Platform.Host;
using platform::Aml.Platform.PublicTextReading;

namespace Aml.Tests;

/// <summary>A platform host of lookupPersons alone, composed as the platform's Program.cs composes its operations: its page
/// objects and its tables from memory at the HTTP boundary, every request that leaves it recorded.</summary>
internal sealed class LookupHost : IAsyncDisposable
{
    private readonly WebApplication _app;

    private LookupHost(WebApplication app, TableStub tables, CloudStandIn objects, ConcurrentQueue<string> sent) => (_app, Tables, Objects, Sent) = (app, tables, objects, sent);

    public TableStub Tables { get; }

    public CloudStandIn Objects { get; }

    /// <summary>Each request to the cloud: its method, URL, headers and body.</summary>
    public ConcurrentQueue<string> Sent { get; }

    public HttpClient Client() => _app.Urls.FirstOrDefault() is { } url ? new HttpClient { BaseAddress = new Uri(url) } : _app.GetTestClient();

    /// <param name="loaded">False: every read of the tables is refused, so the index is never read.</param>
    /// <param name="onPort">A real server, whose limits the test server does not have.</param>
    /// <param name="collected">False: no collection of judgments has completed.</param>
    /// <param name="notRead">Of the judgments collected.</param>
    public static async Task<LookupHost> StartAsync(IReadOnlyList<PageRecord> pages, bool loaded = true, ILoggerProvider? log = null, bool onPort = false, bool collected = true, int notRead = 0)
    {
        var clock = TimeProvider.System;
        var (tables, objects, sent) = (new TableStub(), new CloudStandIn(clock), new ConcurrentQueue<string>());
        foreach (var page in pages) await KeepAsync(objects, page);
        tables.Hold([.. pages]);
        if (!loaded) tables.Instead = _ => new HttpResponseMessage(HttpStatusCode.Forbidden);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        if (onPort) builder.WebHost.UseSetting("urls", "http://127.0.0.1:0");
        else builder.WebHost.UseTestServer();
        builder.AddHostDefaults("aml-platform", PlatformProblemTexts.Of, echoRequestPath: false, recordRequestId: true);
        builder.Logging.SetMinimumLevel(log is null ? LogLevel.Warning : LogLevel.Trace);
        if (log is not null) builder.Logging.AddProvider(log);
        foreach (var (key, value) in new[] { ("Project", "aml-public"), ("Dataset", "aml_public"), ("Location", "asia-east1"), ("Bucket", "bucket-1") })
            builder.Configuration[$"GoogleCloud:{key}"] = value;
        builder.Services.AddSingleton(clock);
        // Registered, so that AddCloudPages composes no identity of its own.
        builder.Services.AddSingleton<IGoogleTokens>(tables);
        builder.Services.AddSingleton(new GoogleApi(new HttpClient(new Cloud(tables, objects, sent)), tables, clock));
        builder.Services.AddCloudPages(builder.Configuration);
        builder.Services.AddSingleton<IJudgmentCoverage>(new StoredCoverage(collected ? LookupPages.Collected with { NotRead = notRead } : null));
        builder.Services.AddPersonLookup(builder.Configuration);
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            foreach (var c in AmlJson.Options.Converters) o.SerializerOptions.Converters.Add(c);
            o.SerializerOptions.TypeInfoResolver = o.SerializerOptions.TypeInfoResolver?.WithAddedModifier(AmlJson.CoreMembers);
            o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        });
        var app = builder.Build();
        app.UseRequestLine();
        app.UseProblemAnswers();
        app.MapLookups();
        await app.StartAsync();
        return new(app, tables, objects, sent);
    }

    // As the platform stores a page it has read: submitted, then saved under its job.
    private static async Task KeepAsync(CloudStandIn objects, PageRecord page)
    {
        var receipt = new PageReceipt(page.PageId, page.Url, PageStatus.Pending, page.RequestedAt);
        var job = PageFetcher.Job(receipt);
        await objects.Store().QueueAsync([(receipt, job)], transient: false, CancellationToken.None);
        Assert.True(await objects.WorkStore().SaveAsync(new(page, job.JobId, job.BatchId), CancellationToken.None));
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
