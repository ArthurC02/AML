using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Stages;
using Aml.Hosting.Host;
using Aml.Infra.PublicTextReading.Platform;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.E2E.Host;

/// <summary>
/// The split's composition (platform-contract.md): with Platform:Url the bank host composes no stage or news model, its
/// platform client logs nothing of its own, each host's job worker and job store are given what its tables hold, and a
/// Platform:Url that is not absolute http or https fails the start.
/// </summary>
[EndToEnd(typeof(HostSetup))]
public sealed class PlatformCompositionTests(ApiHost api) : IClassFixture<ApiHost>
{
    [Fact]
    public void With_a_platform_the_bank_host_composes_no_stage_model_and_reads_no_stage_model_setting()
    {
        // A stage-model setting that stops the one-application start (an LLM URL without its model) is not read in platform mode.
        using var host = api.WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:Url", "http://platform.test");
            b.UseSetting("StageModels:LlmUrl", "http://llm.test");
        });

        Assert.Empty(host.Services.GetServices<IStageReader>());
        Assert.IsType<PlatformNewsStageReadings>(host.Services.GetRequiredService<Core.PublicTextReading.INewsStageReadings>());
    }

    [Fact]
    public void With_a_platform_the_bank_host_composes_no_news_model_and_reads_no_news_model_setting()
    {
        // A news model directory that does not exist stops the one-application start; with a platform it is not read.
        var missing = Path.Combine(Path.GetTempPath(), "aml-no-news-model-" + Guid.NewGuid().ToString("N"));
        using var oneApplication = api.WithWebHostBuilder(b => b.UseSetting("NewsModels:Directory", missing));
        using var split = api.WithWebHostBuilder(b =>
        {
            b.UseSetting("Platform:Url", "http://platform.test");
            b.UseSetting("NewsModels:Directory", missing);
        });

        Assert.ThrowsAny<Exception>(() => oneApplication.CreateClient());
        using var client = split.CreateClient();
        Assert.Null(split.Services.GetService<INewsModel>());
        Assert.True(split.Services.GetRequiredService<Core.PublicTextReading.INewsStageReadings>().ReadsDigests);
    }

    [Fact]
    public void The_platform_client_logs_nothing_of_its_own_and_its_handler_propagates_no_header_and_follows_no_redirect()
    {
        using var host = api.WithWebHostBuilder(b => b.UseSetting("Platform:Url", "http://platform.test"));

        Assert.IsType<PlatformNewsStageReadings>(host.Services.GetRequiredService<Core.PublicTextReading.INewsStageReadings>());
        // The chain the factory builds for the client, from the outer handler to the primary one.
        var chain = new List<HttpMessageHandler>();
        for (HttpMessageHandler? h = host.Services.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(PlatformNewsStageReadings.HttpClientName); h is not null;
            h = (h as DelegatingHandler)?.InnerHandler)
            chain.Add(h);
        Assert.DoesNotContain(chain, h => h.GetType().Name.Contains("Logging", StringComparison.Ordinal));
        var primary = Assert.IsType<SocketsHttpHandler>(chain[^1]);
        Assert.IsType(System.Diagnostics.DistributedContextPropagator.CreateNoOutputPropagator().GetType(), primary.ActivityHeadersPropagator);
        Assert.False(primary.AllowAutoRedirect);
        Assert.False(primary.UseCookies);
    }

    // A page left PENDING without its fetch job, on each host that keeps pages (the platform's, and the bank's without
    // Platform:Url): the host's own job worker queues the job under the id the page names. With Platform:Url the bank host
    // composes no page fetcher (A_platform_that_fails_answers_503_on_the_page_endpoints_...), so it runs no upkeep.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_job_worker_of_a_host_that_keeps_pages_queues_a_page_left_without_its_job(bool platform)
    {
        var ct = TestContext.Current.CancellationToken;
        await using WebApplicationFactory<Program>? bank = platform ? null : new ApiHost();
        await using var platformHost = platform ? new PlatformHost() : null;
        var services = platform ? platformHost!.Services : bank!.Services;
        await using var c = await services.GetRequiredService<Infra.Persistence.SqliteDatabase>().OpenAsync(ct);
        const string url = "https://127.0.0.1/stranded";
        await Dapper.SqlMapper.ExecuteAsync(c, "INSERT INTO web_page (page_id, canonical_url, status, requested_at, job_id, batch_id) " +
            "VALUES (@pageId, @url, 'PENDING', '2026-01-01T00:00:00.0000000Z', 'j-stranded', 'b-stranded')", new { pageId = PageId.Of(url).ToString(), url });

        await Wait.UntilAsync(() => Dapper.SqlMapper.ExecuteScalarAsync<long>(c, "SELECT COUNT(*) FROM job WHERE job_id = 'j-stranded' AND job_type = 'FETCH_PAGE'"),
            n => n == 1, "the stranded page's job", ct);
    }

    // The job store's owners are the stores whose table can hold rows behind its jobs (pipeline-api-and-batch.md#sql-catalog):
    // the bank host has the page store in either mode, as pages kept before a switch to Platform:Url stay in its database;
    // the platform's host composes no search or lookup store and never holds a run.
    [Theory]
    [InlineData("bank", "PageStore,SearchStore,JudgmentLookupStore")]
    [InlineData("bank with Platform:Url", "PageStore,SearchStore,JudgmentLookupStore")]
    [InlineData("platform", "PageStore")]
    public async Task The_job_store_of_each_host_is_given_the_owners_of_the_tables_it_holds(string composition, string owners)
    {
        await using var bank = new ApiHost();
        await using var split = bank.WithWebHostBuilder(b => b.UseSetting("Platform:Url", "http://platform.test"));
        await using var platform = new PlatformHost();
        var services = composition switch { "bank" => bank.Services, "platform" => platform.Services, _ => split.Services };

        Assert.Equal(owners, string.Join(',', services.GetServices<Infra.Jobs.IJobOwner>().Select(o => o.GetType().Name)));
    }

    [Theory]
    [InlineData("platform.test")]
    [InlineData("/v1")]
    [InlineData("ftp://platform.test/")]
    public void A_platform_url_that_is_not_absolute_http_fails_the_start(string url)
    {
        using var host = api.WithWebHostBuilder(b => b.UseSetting("Platform:Url", url));

        var e = Assert.Throws<InvalidOperationException>(() => host.CreateClient());

        Assert.Equal("Platform:Url must be an absolute http or https URL.", e.Message);
    }

    // An allowlist nobody would read, a provider whose every result would be dropped, and waits a search's pages do not outlast.
    [Theory]
    [InlineData("Platform:Url", "http://platform.test", "Search:AllowedHosts:0", "news.example.test", "Search:AllowedHosts is the platform's setting")]
    [InlineData("Search:Provider", "gemini", "Search:Gemini:ApiKey", "test-key", "Search:AllowedHosts names no host")]
    [InlineData("Platform:Url", "http://platform.test", "Search:MaxWaitMinutes", "91", "can need its pages for 120.7 minutes")]
    public void Search_settings_that_would_be_ignored_or_find_nothing_fail_the_start(string setting, string value, string other, string otherValue, string message)
    {
        using var host = api.WithWebHostBuilder(b => b.UseSetting(setting, value).UseSetting(other, otherValue).UseSetting("Search:Gemini:Model", "test-model"));

        Assert.Contains(message, Assert.Throws<InvalidOperationException>(() => host.CreateClient()).Message, StringComparison.Ordinal);
    }
}
