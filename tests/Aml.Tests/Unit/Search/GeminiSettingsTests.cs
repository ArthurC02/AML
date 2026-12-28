using Aml.Core.Search;
using Aml.Infra.Search.Gemini;
using static Aml.Tests.Unit.Search.GeminiStandIn;

namespace Aml.Tests.Unit.Search;

[Unit(typeof(GeminiWebSearch))]
public class GeminiSettingsTests
{
    public static TheoryData<string?, string?, string?, string?, string> SettingRows => new()
    {
        { "", null, null, null, "none" },
        { null, Key, null, null, "none" },
        { "gemini", Key, "m-1.5_x", null, "https://generativelanguage.googleapis.com/" },
        { "Gemini", Key, "m", "https://proxy.example.test/gl", "https://proxy.example.test/gl/" },
        { "bing", Key, "m", null, "Search:Provider names an unknown provider; those built are \"gemini\" and \"vertex\"." },
        { "gemini", null, "m", null, "Search:Provider is gemini but Search:Gemini:ApiKey is not set." },
        { null, " ", null, null, "Search:Gemini:ApiKey is set but empty." },
        { "gemini", Key, null, null, "Search:Provider is gemini but Search:Gemini:Model is not set." },
        { "gemini", Key, "m:x", null, "Search:Gemini:Model must be a model name of letters, digits, '.', '-' and '_'." },
        { "gemini", Key, "m", "http://gemini.example.test/", "Search:Gemini:BaseUrl must be an absolute https URL without user info, query or fragment." },
        { "gemini", Key, "m", "not a url", "Search:Gemini:BaseUrl must be an absolute https URL without user info, query or fragment." },
        { "gemini", Key, "m", "https://user:KEY-SECRET-4711@gemini.example.test/", "Search:Gemini:BaseUrl must be an absolute https URL without user info, query or fragment." },
        { "gemini", Key, "m", "https://gemini.example.test/?key=KEY-SECRET-4711", "Search:Gemini:BaseUrl must be an absolute https URL without user info, query or fragment." },
        { "gemini", Key, "m", "https://gemini.example.test/#KEY-SECRET-4711", "Search:Gemini:BaseUrl must be an absolute https URL without user info, query or fragment." },
        { "gemini", Key, "m", "", "https://generativelanguage.googleapis.com/" },
        { "gemini", "KEY SECRET-4711", "m", null, "Search:Gemini:ApiKey must be visible ASCII characters with no white space." },
        { "gemini", "KEY-SECRET-4711é", "m", null, "Search:Gemini:ApiKey must be visible ASCII characters with no white space." },
        { null, Key + "\n", null, null, "Search:Gemini:ApiKey must be visible ASCII characters with no white space." },
    };

    [Theory]
    [MemberData(nameof(SettingRows))]
    public void Settings_are_read_or_stop_the_start_without_the_key(string? provider, string? key, string? model, string? baseUrl, string expected)
    {
        try
        {
            var settings = GeminiSettings.Read(provider, key, model, baseUrl);
            Assert.Equal(expected, settings?.BaseUrl.AbsoluteUri ?? "none");
            if (settings is not null) Assert.Equal((key, model), (settings.ApiKey, settings.Model));
            Assert.DoesNotContain("SECRET", settings?.ToString() ?? "", StringComparison.Ordinal);
        }
        catch (InvalidOperationException e)
        {
            Assert.Equal(expected, e.Message);
            Assert.DoesNotContain("SECRET", e.ToString(), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(null, "global", "m", "Search:Provider is vertex but GoogleCloud:Project is not set.")]
    [InlineData("SECRET/x", "global", "m", "GoogleCloud:Project must be a project id of lower-case letters, digits and '-'.")]
    [InlineData("p", null, "m", "Search:Provider is vertex but Search:Vertex:Location is not set.")]
    [InlineData("p", "SECRET.example/x-1", "m", "Search:Vertex:Location must be a region such as asia-east1, us, eu or global.")]
    [InlineData("p", "asia", "m", "Search:Vertex:Location must be a region such as asia-east1, us, eu or global.")]
    [InlineData("p", "global", null, "Search:Provider is vertex but Search:Vertex:Model is not set.")]
    [InlineData("p", "global", "SECRET/m", "Search:Vertex:Model must be a model name of letters, digits, '.', '-' and '_'.")]
    public void Vertex_settings_that_cannot_work_stop_the_start_naming_the_setting(string? project, string? location, string? model, string message) =>
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => GeminiSettings.ReadVertex(project, location, model)).Message);

    [Theory]
    [InlineData(Key + "\n")]
    [InlineData("KEY SECRET-4711")]
    [InlineData("KEY-SECRET-4711é")]
    public async Task A_key_no_header_may_carry_is_refused_before_sending_without_the_key_in_any_exception(string key)
    {
        var fake = new Gemini(() => Json("{}"));
        var search = new GeminiWebSearch(new HttpClient(fake), Settings with { ApiKey = key }, WebStub.Dns(), TimeProvider.System);

        var e = await Assert.ThrowsAnyAsync<Exception>(() => search.SearchAsync(Query, 10, TestContext.Current.CancellationToken));

        Assert.IsType<WebSearchProviderFaultException>(e);
        Assert.Equal("Search:Gemini:ApiKey is not a valid header value.", e.Message);
        Assert.DoesNotContain("SECRET", e.ToString(), StringComparison.Ordinal);
        Assert.Empty(fake.Requests);
    }
}
