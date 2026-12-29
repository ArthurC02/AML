using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Aml.Hosting.Host;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Integration.Host;

[Integration(typeof(HostSetup))]
public sealed class PlatformApiTests
{
    [Theory]
    [InlineData(true, 200, true)]
    [InlineData(true, 201, false)]
    [InlineData(false, 201, true)]
    public void Only_the_platform_host_refuses_to_start_with_an_assessor_version_over_200_characters(bool platformHost, int versionLength, bool starts)
    {
        (string Key, string Value)[] settings = [("StageModels:LlmUrl", "http://ollama.test:11434"), ("StageModels:LlmModel", new string('m', versionLength - ":0123456789ab".Length))];
        using var platform = new PlatformHost(null, "Warning", "Development", settings);
        using var bank = new ApiHost();
        using var bankHost = bank.WithWebHostBuilder(b => Array.ForEach(settings, s => b.UseSetting(s.Key, s.Value)));
        IServiceProvider Start() => platformHost ? platform.Services : bankHost.Services;

        if (starts) Assert.NotNull(Start().GetService<Core.PublicTextReading.Documents.IPageAssessor>());
        else Assert.Equal("StageModels:LlmModel gives a page assessment version over 200 characters; name the model by a shorter tag, or set StageModels:PageAssessment to false.",
            Assert.Throws<InvalidOperationException>(Start).Message);
    }

    [Fact]
    public async Task A_framework_written_problem_takes_its_title_and_detail_from_the_platform_s_codes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = new PlatformHost();
        using var client = host.CreateClient();

        using var answer = await client.GetAsync("/v1/no-such-route", ct);

        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        var entry = Aml.Core.SharedKernel.Codes.SharedCodes.Table.Find("NOT_FOUND")!;
        Assert.Equal((HttpStatusCode.NotFound, "/api/v1/codes/NOT_FOUND", entry.Name, entry.Description),
            (answer.StatusCode, (string?)problem["type"], (string?)problem["title"], (string?)problem["detail"]));
    }

    [Fact]
    public async Task Health_check_pings_the_platform_database_as_the_bank_host_does()
    {
        await using var host = new PlatformHost();
        using var client = host.CreateClient();

        Assert.Equal("Healthy", await client.GetStringAsync("/health", TestContext.Current.CancellationToken));
        Assert.Equal(["database"], host.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckServiceOptions>>()
            .Value.Registrations.Select(r => r.Name));
    }

    [Fact]
    public async Task The_openapi_document_equals_its_snapshot_and_its_operations_are_described()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = new PlatformHost();
        using var client = host.CreateClient();

        var openApi = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json", ct))!;
        Assert.All(openApi["paths"]!.AsObject().SelectMany(p => p.Value!.AsObject()), o =>
        {
            Assert.False(string.IsNullOrEmpty((string?)o.Value!["operationId"]));
            Assert.Single(o.Value!["tags"]!.AsArray());
            Assert.False(string.IsNullOrEmpty((string?)o.Value!["description"]));
        });

        openApi.AsObject().Remove("servers");
        await ContractTests.AssertSnapshotsAsync(Folder(), new() { ["openapi.json"] = openApi }, ct);
    }

    private static string Folder([CallerFilePath] string source = "") => Path.Combine(Path.GetDirectoryName(source)!, "PlatformContract");
}
