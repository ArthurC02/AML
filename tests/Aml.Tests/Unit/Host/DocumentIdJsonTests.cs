using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;

namespace Aml.Tests.Unit.Host;

[Unit(typeof(AmlJson))]
public class DocumentIdJsonTests
{
    private const string Text = "0a19321d829332193f4b2fdf8349753a4411e557bea94406edafde4397f92cbf";
    private static readonly DocumentId Id = DocumentId.Parse(Text);

    [Fact]
    public void A_document_id_is_written_as_its_text_and_read_back()
    {
        var page = new RequestedDocument(Id, DocumentStatus.Read);
        var json = JsonSerializer.Serialize(page, AmlJson.Options);

        Assert.Equal($$"""{"documentId":"{{Text}}","status":"READ"}""", json);
        Assert.Equal(page, JsonSerializer.Deserialize<RequestedDocument>(json, AmlJson.Options));
    }

    [Theory]
    [InlineData(true, $$"""{"query":1,"rank":1,"url":"https://news.example.test/case/7","outcome":"ALLOWED","documentId":"{{Text}}"}""")]
    [InlineData(false, """{"query":1,"rank":1,"url":"https://news.example.test/case/7","outcome":"ALLOWED"}""")]
    public void A_nullable_document_id_is_its_text_or_left_out(bool given, string expected)
    {
        var result = new SearchResult(1, 1, "https://news.example.test/case/7", null, SearchResultOutcome.Allowed, DocumentId: given ? Id : null);
        var json = JsonSerializer.Serialize(result, AmlJson.Options);

        Assert.Equal(expected, json);
        Assert.Equal(result.DocumentId, JsonSerializer.Deserialize<SearchResult>(json, AmlJson.Options)!.DocumentId);
    }

    [Fact]
    public void A_document_id_as_a_dictionary_key_is_its_text()
    {
        var byId = new Dictionary<DocumentId, int> { [Id] = 1 };
        var json = JsonSerializer.Serialize(byId, AmlJson.Options);

        Assert.Equal($$"""{"{{Text}}":1}""", json);
        Assert.Equal(byId, JsonSerializer.Deserialize<Dictionary<DocumentId, int>>(json, AmlJson.Options));
    }

    [Theory]
    [InlineData("\"QZMARK7\"")]
    [InlineData("7")]
    public void Text_that_is_no_document_id_is_refused(string value) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DocumentId>(value, AmlJson.Options));

    [Fact]
    public void A_dictionary_key_that_is_no_document_id_is_refused() =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Dictionary<DocumentId, int>>("""{"QZMARK7":1}""", AmlJson.Options));

    [Theory]
    [InlineData("""{"status":"READ"}""")]
    [InlineData("""{"documentId":null,"status":"READ"}""")]
    public void A_missing_document_id_fails_the_read(string json) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<RequestedDocument>(json, AmlJson.Options));
}
