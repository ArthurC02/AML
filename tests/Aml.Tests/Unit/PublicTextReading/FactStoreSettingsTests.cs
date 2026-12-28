using Aml.Hosting.PublicTextReading;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;
using Aml.Services.Ports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(FactStoreSettings), typeof(FactStoreConfiguration))]
public class FactStoreSettingsTests
{
    [Theory]
    [InlineData(null, "aml_public", "asia-east1", "GoogleCloud:Project is not set.")]
    [InlineData("aml-public", " ", "asia-east1", "GoogleCloud:Dataset is not set.")]
    [InlineData("aml-public", "aml_public", "", "GoogleCloud:Location is not set.")]
    [InlineData("Bad`x", "aml_public", "asia-east1", "GoogleCloud:Project must be a project id: 6 to 30 lower-case letters, digits and hyphens, a letter first and no hyphen last.")]
    [InlineData("aml-public", "bad-x", "asia-east1", "GoogleCloud:Dataset must be a dataset name: at most 1024 letters, digits and underscores.")]
    [InlineData("aml-public", "aml_public", "asia-east1\n", "GoogleCloud:Location must be a region such as asia-east1.")]
    public void A_bad_setting_stops_the_start_by_name(string? project, string? dataset, string? location, string expected) =>
        Assert.Equal(expected, Assert.Throws<InvalidOperationException>(() => FactStoreSettings.Read(project, dataset, location)).Message);

    [Fact]
    public void A_host_composes_the_store_from_its_settings()
    {
        using var server = new FactStoreStub();
        using var http = new HttpClient(server, disposeHandler: false);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GoogleCloud:Project"] = "aml-public",
            ["GoogleCloud:Dataset"] = "aml_public",
            ["GoogleCloud:Location"] = "asia-east1",
        }).Build();
        var services = new ServiceCollection().AddSingleton(TimeProvider.System).AddSingleton(new GoogleApi(http, server, TimeProvider.System));
        services.AddFactStore(configuration);
        using var host = services.BuildServiceProvider();

        Assert.IsType<BigQueryFactStore>(host.GetRequiredService<IFactStore>());
        Assert.Equal(FactStoreStub.Settings, host.GetRequiredService<FactStoreSettings>());
    }
}
