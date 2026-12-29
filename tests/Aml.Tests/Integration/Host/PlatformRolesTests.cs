extern alias platform;

using System.Net;
using Aml.Services.Ports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using platform::Aml.Platform.Roles;

namespace Aml.Tests.Integration.Host;

[Integration(typeof(PlatformRole), typeof(SearchClients))]
public sealed class PlatformRolesTests : PlatformRoleTestBase
{
    private static readonly string[] Operations =
    [
        "POST /v1/readings", "POST /v1/documents", "POST /v1/documents/lookup", "GET /v1/documents/none", "DELETE /v1/documents/none", "POST /v1/searches", "POST /v1/lookups",
        "POST /internal/documents", "POST /internal/searches", "POST /internal/tasks/document", "POST /internal/sweep", "POST /internal/collection", "GET /openapi/v1.json", "GET /health",
    ];

    [Theory]
    [InlineData("", "415 415 415 404 405 501 404 404 404 404 404 404 200 200")]
    [InlineData("evidence-api", "415 415 415 404 405 415 415 404 404 404 404 404 200 200")]
    [InlineData("search", "404 404 404 404 404 404 404 415 415 404 200 200 404 200")]
    [InlineData("acquisition", "404 404 404 404 404 404 404 404 404 200 404 404 404 200")]
    public async Task A_role_serves_its_own_operations_only(string role, string statuses)
    {
        using var search = PlatformStub.Replying(HttpStatusCode.NotFound);
        await using var host = role.Length == 0 ? new PlatformHost() : CloudRoles.Host(role, _cloud, _clock, search);
        using var client = host.CreateClient();
        var answered = new List<int>();
        foreach (var operation in Operations.Select(o => o.Split(' ')))
        {
            using var answer = await client.SendAsync(new HttpRequestMessage(new HttpMethod(operation[0]), operation[1]), Ct);
            answered.Add((int)answer.StatusCode);
        }

        Assert.Equal(statuses, string.Join(' ', answered));
    }

    [Theory]
    [InlineData("evidence-api")]
    [InlineData("search")]
    [InlineData("acquisition")]
    public async Task A_role_has_no_database_job_table_or_worker_and_asks_its_bucket_nothing_for_its_health(string role)
    {
        await using var host = CloudRoles.Host(role, _cloud, _clock);
        using var client = host.CreateClient();

        Assert.Equal("Healthy", await client.GetStringAsync("/health", Ct));

        Assert.Empty(_cloud.Landed);
        Assert.Null(host.Services.GetService<Infra.Persistence.SqliteDatabase>());
        Assert.Null(host.Services.GetService<IJobStore>());
        Assert.DoesNotContain(host.Services.GetServices<IHostedService>(), h => h is Aml.Hosting.Host.JobWorker);
        Assert.IsType<Infra.PublicTextReading.GoogleCloud.Documents.CloudDocumentStore>(host.Services.GetRequiredService<IDocumentStore>());
    }

    [Theory]
    [InlineData("", "GoogleCloud:Bucket", "bucket-1", "GoogleCloud:Bucket is set but Platform:Role is not.")]
    [InlineData("", "Callers:bank:Account", "aml-bank@project-1.iam.gserviceaccount.com", "Callers is set but Platform:Role is not: nothing in front of the one process proves who calls.")]
    [InlineData("evidence-api", "Callers:bank:Account", "", "Callers:bank:Account is not set, or is no service account's address.")]
    [InlineData("reader", "", "", "Platform:Role must be evidence-api, search or acquisition, or unset.")]
    [InlineData("evidence-api", "GoogleCloud:Bucket", "", "Platform:Role is set but GoogleCloud:Bucket is not.")]
    [InlineData("evidence-api", "Platform:SearchUrl", "", "Platform:SearchUrl is not set.")]
    [InlineData("evidence-api", "Platform:SearchUrl", "search", "Platform:SearchUrl must be an absolute http or https URL.")]
    [InlineData("evidence-api", "Platform:SearchUrl", "http://search.example.test", "Platform:Audience needs an https Platform:SearchUrl: the identity token would cross in the clear.")]
    [InlineData("evidence-api", "Platform:Audience", "", "Platform:Audience is not set.")]
    [InlineData("evidence-api", "Platform:TimeoutSeconds", "", "Platform:TimeoutSeconds is not set.")]
    [InlineData("evidence-api", "StageModels:LlmUrl", "", "StageModels:LlmUrl is not set.")]
    [InlineData("evidence-api", "GoogleCloud:Dataset", "", "GoogleCloud:Dataset is not set.")]
    [InlineData("search", "Search:Provider", "", "Search:Provider is not set.")]
    [InlineData("acquisition", "StageModels:LlmUrl", "", "StageModels:LlmUrl is not set.")]
    [InlineData("evidence-api", "Platform:TimeoutSeconds", "121", "Platform:TimeoutSeconds must be above zero and at most Batch:Timeout.")]
    [InlineData("search", "GoogleCloud:Tasks:Queue", "", "GoogleCloud:Tasks:Queue is not set, or not of the shape its name has.")]
    [InlineData("acquisition", "GoogleCloud:Tasks:MaxAttempts", "", "GoogleCloud:Tasks:MaxAttempts is not set.")]
    [InlineData("acquisition", "GoogleCloud:Dataset", "", "GoogleCloud:Dataset is not set.")]
    [InlineData("evidence-api", "Batch:Timeout", "00:05:00", "Batch:Timeout must be above zero and below Batch:Lease.")]
    [InlineData("acquisition", "Batch:Timeout", "00:05:00", "Batch:Timeout must be above zero and below Batch:Lease.")]
    public void A_setting_missing_or_wrong_stops_the_start_by_name(string role, string key, string value, string message)
    {
        (string, string)[] changed = key.Length == 0 ? [] : [(key, value)];
        using var host = role.Length == 0 ? new PlatformHost(settings: changed) : CloudRoles.Host(role, _cloud, _clock, settings: changed);

        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => host.CreateClient()).Message);
    }
}
