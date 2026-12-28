using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aml.Hosting.Host;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Architecture.Host;

[Architecture(typeof(HostSetup))]
public sealed class RequestLimitTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_body_over_the_limit_is_a_413_problem_with_its_fix(bool multipart)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = new ApiHost();
        var log = new EveryLog();
        await using var api = host.WithWebHostBuilder(b => b.UseSetting("Api:MaxRequestBytes", "1024").UseSetting("urls", "http://127.0.0.1:0")
            .ConfigureTestServices(s => s.AddSingleton<ILoggerProvider>(log)));
        api.UseKestrel();
        api.StartServer();
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.ExpectContinue = true;

        using var response = await PostTooLargeAsync(client, multipart, ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(("/api/v1/codes/HTTP_ERROR", 413), (problem.GetProperty("type").GetString(), problem.GetProperty("status").GetInt32()));
        var error = Assert.Single(problem.GetProperty("errors").EnumerateArray());
        Assert.Equal(("POST", "/api/v1/cases"), (error.GetProperty("method").GetString(), error.GetProperty("path").GetString()));
        Assert.Equal("Send fewer or smaller files per request: the request body is over the operation's limit, at most Api:MaxRequestBytes.",
            problem.GetProperty("fix").GetString());
        Assert.DoesNotContain(log.Entries, e => e.StartsWith("Error", StringComparison.Ordinal) || e.Contains("BadHttpRequestException", StringComparison.Ordinal));
    }

    private static async Task<HttpResponseMessage> PostTooLargeAsync(HttpClient client, bool multipart, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent("S1"), "subjectRef" },
            { new StringContent("T1"), "triggerEventId" },
            { new StringContent(new string('x', 4096)), "files", "案件資訊.txt" },
        };
        return multipart
            ? await client.PostAsync("/api/v1/cases", form, ct)
            : await client.PostAsJsonAsync("/api/v1/cases",
                new { subjectRef = "S1", triggerEventId = "T1", files = new Dictionary<string, string> { ["案件資訊.txt"] = new('x', 4096) } }, ct);
    }
}
