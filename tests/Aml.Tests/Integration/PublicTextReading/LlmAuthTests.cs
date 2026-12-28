using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Documents;
using Aml.Hosting.PublicTextReading;
using Aml.Services.Jobs;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(StageModelsConfiguration))]
public sealed class LlmAuthTests
{
    [Theory]
    [InlineData("test-secret-key", "none", "Bearer test-secret-key", "none")]
    [InlineData("", null, "", null)]
    [InlineData(null, "", "", null)]
    public async Task Optional_api_key_and_reasoning_effort_are_forwarded_only_when_set(string? apiKey, string? effort, string expectedAuth, string? expectedEffort)
    {
        var ct = TestContext.Current.CancellationToken;
        var (seenAuth, seenEffort) = ("", (string?)null);
        await using var server = StartServer((auth, body) => (seenAuth, seenEffort) = (auth, (string?)body?["reasoning_effort"]));
        await server.StartAsync(ct);
        await using var provider = BuildProvider(server.Urls.Single() + "/v1", apiKey, effort);

        Assert.NotNull(await provider.GetRequiredService<IPageAssessor>().AssessAsync("測試頁面。", TimeSpan.FromSeconds(10), ct));
        Assert.Equal((expectedAuth, expectedEffort), (seenAuth, seenEffort));
    }

    [Theory]
    [InlineData("http://example.test:11434", "test-secret-key", null)]
    [InlineData("http://ollama.test:11434", "   ", null)]
    [InlineData("http://ollama.test:11434", "key with space", null)]
    [InlineData("http://ollama.test:11434", "key\nheader", null)]
    [InlineData("http://ollama.test:11434", null, "none extra")]
    public void Invalid_key_transport_or_reasoning_effort_stops_configuration(string url, string? apiKey, string? effort) =>
        Assert.Throws<InvalidOperationException>(() => BuildProvider(url, apiKey, effort));

    [Fact]
    public void An_api_key_is_allowed_over_https_on_a_remote_host()
    {
        using var provider = BuildProvider("https://example.test", "test-secret-key", "none");
        Assert.NotNull(provider.GetRequiredService<IPageAssessor>());
    }

    private static ServiceProvider BuildProvider(string url, string? apiKey, string? effort)
    {
        var settings = new Dictionary<string, string?>
        {
            ["StageModels:LlmUrl"] = url,
            ["StageModels:LlmModel"] = "gemma4",
            ["StageModels:LlmApiKey"] = apiKey,
            ["StageModels:LlmReasoningEffort"] = effort,
        };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddStageModels(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), new BatchOptions());
        return services.BuildServiceProvider();
    }

    private static WebApplication StartServer(Action<string, JsonNode?> capture)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.MapPost("/v1/chat/completions", async (HttpRequest request) =>
        {
            capture(request.Headers.Authorization.ToString(), await JsonNode.ParseAsync(request.Body));
            return Results.Json(new { choices = new[] { new { message = new { content = """{"category":"NONE","organised":false,"parties":[]}""" } } } });
        });
        return app;
    }
}
