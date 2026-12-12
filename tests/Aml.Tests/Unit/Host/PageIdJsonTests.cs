using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;

namespace Aml.Tests.Unit.Host;

/// <summary>
/// A page id in the stored and wire JSON (AmlJson): written as its text wherever it stands (a value, a nullable value, a
/// dictionary key), read back the same, and any other text refused rather than read as an id.
/// </summary>
[Unit(typeof(AmlJson))]
public class PageIdJsonTests
{
    private const string Text = "0a19321d829332193f4b2fdf8349753a4411e557bea94406edafde4397f92cbf";
    private static readonly PageId Id = PageId.Parse(Text);

    [Fact]
    public void A_page_id_is_written_as_its_text_and_read_back()
    {
        var page = new RequestedPage(Id, PageStatus.Read);
        var json = JsonSerializer.Serialize(page, AmlJson.Options);

        Assert.Equal($$"""{"pageId":"{{Text}}","status":"READ"}""", json);
        Assert.Equal(page, JsonSerializer.Deserialize<RequestedPage>(json, AmlJson.Options));
    }

    [Theory]
    [InlineData(true, $$"""{"query":1,"rank":1,"url":"https://news.example.test/case/7","outcome":"KEPT","pageId":"{{Text}}"}""")]
    [InlineData(false, """{"query":1,"rank":1,"url":"https://news.example.test/case/7","outcome":"KEPT"}""")]
    public void A_nullable_page_id_is_its_text_or_left_out(bool given, string expected)
    {
        var result = new SearchResult(1, 1, "https://news.example.test/case/7", null, SearchResultOutcome.Kept, PageId: given ? Id : null);
        var json = JsonSerializer.Serialize(result, AmlJson.Options);

        Assert.Equal(expected, json);
        Assert.Equal(result.PageId, JsonSerializer.Deserialize<SearchResult>(json, AmlJson.Options)!.PageId);
    }

    [Fact]
    public void A_page_id_as_a_dictionary_key_is_its_text()
    {
        var byId = new Dictionary<PageId, int> { [Id] = 1 };
        var json = JsonSerializer.Serialize(byId, AmlJson.Options);

        Assert.Equal($$"""{"{{Text}}":1}""", json);
        Assert.Equal(byId, JsonSerializer.Deserialize<Dictionary<PageId, int>>(json, AmlJson.Options));
    }

    [Theory]
    [InlineData("\"QZMARK7\"")]
    [InlineData("\"0A19321D829332193F4B2FDF8349753A4411E557BEA94406EDAFDE4397F92CBF\"")]
    [InlineData("\"\"")]
    [InlineData("7")]
    public void Text_that_is_no_page_id_is_refused(string value) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PageId>(value, AmlJson.Options));

    [Fact]
    public void A_dictionary_key_that_is_no_page_id_is_refused() =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Dictionary<PageId, int>>("""{"QZMARK7":1}""", AmlJson.Options));

    // A record that must hold a page id refuses JSON without one, as one that must hold an enum does.
    [Theory]
    [InlineData("""{"status":"READ"}""")]
    [InlineData("""{"pageId":null,"status":"READ"}""")]
    public void A_missing_page_id_fails_the_read(string json) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<RequestedPage>(json, AmlJson.Options));
}
