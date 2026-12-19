using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Hosting.PublicTextReading;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.E2E.PublicTextReading;

/// <summary>The news model's settings on the bank host and the platform (watchlist-and-adverse-information.md#paired-evidence-opt-in): without
/// them no model is composed; the evidence directory without the pair fails the start.</summary>
[EndToEnd(typeof(NewsModelConfiguration))]
public sealed class NewsModelCompositionTests(ApiHost api) : IClassFixture<ApiHost>
{
    [Fact]
    public void Without_the_settings_no_news_model_is_composed()
    {
        using var client = api.CreateClient();

        Assert.Null(api.Services.GetService<INewsModel>());
    }

    [Fact]
    public void An_evidence_directory_without_the_news_model_directory_fails_the_start()
    {
        using var host = api.WithWebHostBuilder(b => b.UseSetting("NewsModels:EvidenceDirectory", Path.GetTempPath()));

        var e = Assert.Throws<InvalidOperationException>(() => host.CreateClient());

        Assert.Equal("NewsModels:EvidenceDirectory needs NewsModels:Directory.", e.Message);
    }

    [Fact]
    public void On_the_platform_too_an_evidence_directory_without_the_news_model_directory_fails_the_start()
    {
        using var platform = new PlatformHost(settings: [("NewsModels:EvidenceDirectory", Path.GetTempPath())]);

        var e = Assert.Throws<InvalidOperationException>(() => platform.CreateClient());

        Assert.Equal("NewsModels:EvidenceDirectory needs NewsModels:Directory.", e.Message);
    }
}
