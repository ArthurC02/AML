using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Codes;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Services.PublicTextReading.Lookups;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(PersonLookup))]
public sealed class PlatformLookupRefusalApiTests
{
    private static StringContent Json(string body, string mediaType = "application/json") => new(body, Encoding.UTF8, mediaType);

    [Theory]
    [InlineData("""{"nameForms":["張文華有限公司"],"subjectKind":"LEGAL_PERSON"}""", true, HttpStatusCode.UnprocessableEntity, "LOOKUP_KIND_NOT_SUPPORTED")]
    [InlineData("""{"nameForms":[],"subjectKind":"LEGAL_PERSON"}""", true, HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("""{"nameForms":["張文華有限公司"],"subjectKind":"LEGAL_PERSON"}""", false, HttpStatusCode.ServiceUnavailable, "LOOKUP_NOT_READY")]
    public async Task A_legal_person_is_refused_and_not_answered_as_not_found(string body, bool loaded, HttpStatusCode status, string code)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await LookupHost.StartAsync([DocumentLookups.Of("被告張文華遭起訴。", DocumentLookups.Day)], loaded);
        using var client = host.Client();

        using var answer = await client.PostAsync("/v1/lookups", Json(body), ct);

        var text = await answer.Content.ReadAsStringAsync(ct);
        var problem = JsonNode.Parse(text)!;
        Assert.Equal((status, "/api/v1/codes/" + code), (answer.StatusCode, (string?)problem["type"]));
        Assert.DoesNotContain("張", text, StringComparison.Ordinal);
        Assert.All(host.Sent, s => Assert.StartsWith("GET https://bigquery.googleapis.com/", s, StringComparison.Ordinal));
        if (status != HttpStatusCode.UnprocessableEntity) return;
        Assert.Equal((ReadingCodes.Table.Find(PersonLookupCodes.KindNotSupported)!.Name, "subjectKind", code), ((string?)problem["title"], (string?)problem["errors"]![0]!["parameter"], (string?)problem["errors"]![0]!["problem"]));
        Assert.Equal("Do not send a legal person: they are not looked up yet, and this is not an answer that nothing was found.", (string?)problem["fix"]);
    }

    [Theory]
    [InlineData("null", """[{"parameter":"nameForms","problem":"MISSING"},{"parameter":"subjectKind","problem":"MISSING"}]""")]
    [InlineData("""{"nameForms":[],"subjectKind":"NATURAL_PERSON"}""", """[{"parameter":"nameForms","problem":"MISSING"}]""")]
    [InlineData("""{"nameForms":["a",null," ","{201}"],"subjectKind":"NATURAL_PERSON"}""", """[{"parameter":"nameForms[1]","problem":"MISSING"},{"parameter":"nameForms[2]","problem":"MISSING"},{"parameter":"nameForms[3]","problem":"SIZE"}]""")]
    [InlineData("""{"nameForms":["{200}"],"subjectKind":"NATURAL_PERSON"}""", null)]
    [InlineData("{51}", """[{"parameter":"nameForms","problem":"COUNT"}]""")]
    [InlineData("""{"nameForms":["a"],"subjectKind":"張文華"}""", """[{"parameter":"subjectKind","problem":"MALFORMED"}]""")]
    [InlineData("""{"nameForms":["a"],"subjectKind":"natural_person"}""", """[{"parameter":"subjectKind","problem":"MALFORMED"}]""")]
    [InlineData("""{"nameForms":["a"],"subjectKind":0}""", """[{"parameter":"body","problem":"MALFORMED"}]""")]
    [InlineData("""{{a},"birthYear":1799}""", """[{"parameter":"birthYear","problem":"RANGE"}]""")]
    [InlineData("""{{a},"birthYear":9998}""", """[{"parameter":"birthYear","problem":"RANGE"}]""")]
    [InlineData("""{{a},"birthYear":1800}""", null)]
    [InlineData("""{{a},"birthYear":"張文華"}""", """[{"parameter":"body","problem":"MALFORMED"}]""")]
    [InlineData("""{{a},"張文華":1980}""", """[{"parameter":"body","problem":"UNKNOWN_FIELD"}]""")]
    [InlineData("""{{a},"sources":["WEB_PAGE","JUDGMENT"],"pageSize":1}""", null)]
    [InlineData("""{{a},"sources":[]}""", """[{"parameter":"sources","problem":"MISSING"}]""")]
    [InlineData("""{{a},"sources":["JUDGMENT","JUDGMENT","JUDGMENT"]}""", """[{"parameter":"sources","problem":"COUNT"}]""")]
    [InlineData("""{{a},"sources":[null,"張文華"]}""", """[{"parameter":"sources[0]","problem":"MISSING"},{"parameter":"sources[1]","problem":"MALFORMED"}]""")]
    [InlineData("""{{a},"pageSize":0}""", """[{"parameter":"pageSize","problem":"RANGE"}]""")]
    [InlineData("""{{a},"pageSize":101}""", """[{"parameter":"pageSize","problem":"RANGE"}]""")]
    [InlineData("""{{a},"pageToken":"張文華"}""", """[{"parameter":"pageToken","problem":"MALFORMED"}]""")]
    [InlineData("""{{a},"pageToken":""}""", """[{"parameter":"pageToken","problem":"MALFORMED"}]""")]
    public async Task A_request_that_cannot_be_looked_up_names_the_parameter_only(string body, string? errors)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await LookupHost.StartAsync([]);
        using var client = host.Client();
        body = body.Replace("{201}", new string('字', 201), StringComparison.Ordinal).Replace("{200}", new string('字', 200), StringComparison.Ordinal)
            .Replace("{a}", "\"nameForms\":[\"a\"],\"subjectKind\":\"NATURAL_PERSON\"", StringComparison.Ordinal)
            .Replace("{51}", JsonSerializer.Serialize(new { nameForms = Enumerable.Repeat("a", 51), subjectKind = "NATURAL_PERSON" }), StringComparison.Ordinal);

        using var answer = await client.PostAsync("/v1/lookups", Json(body), ct);

        var text = await answer.Content.ReadAsStringAsync(ct);
        Assert.Equal(errors is null ? HttpStatusCode.OK : HttpStatusCode.BadRequest, answer.StatusCode);
        if (errors is null) return;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(errors), JsonNode.Parse(text)!["errors"]), text);
        Assert.DoesNotContain("張", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "application/json", HttpStatusCode.ServiceUnavailable, "LOOKUP_NOT_READY")]
    [InlineData(true, "text/plain", HttpStatusCode.UnsupportedMediaType, "HTTP_ERROR")]
    public async Task When_the_index_cannot_be_read_and_for_another_type_the_body_is_not_read(bool loaded, string mediaType, HttpStatusCode status, string code)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await LookupHost.StartAsync([], loaded);
        using var client = host.Client();

        using var answer = await client.PostAsync("/v1/lookups", Json("not read", mediaType), ct);

        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal((status, "/api/v1/codes/" + code), (answer.StatusCode, (string?)problem["type"]));
        if (!loaded) Assert.Equal(ReadingCodes.Table.Find(PersonLookupCodes.NotReady)!.Name, (string?)problem["title"]);
    }

    [Fact]
    public async Task The_largest_request_is_read_and_a_body_over_the_limit_is_not()
    {
        var ct = TestContext.Current.CancellationToken;
        using var log = new EveryLog();
        await using var host = await LookupHost.StartAsync([], log: log, onPort: true);
        using var client = host.Client();
        var largest = $"{{\"nameForms\":[{string.Join(',', Enumerable.Repeat($"\"{string.Concat(Enumerable.Repeat("\\u5F35", 200))}\"", 50))}],\"subjectKind\":\"NATURAL_PERSON\",\"birthYear\":1987}}";

        using var read = await client.PostAsync("/v1/lookups", Json(largest), ct);
        using var refused = await client.PostAsync("/v1/lookups", Json(largest + new string(' ', 65_537 - largest.Length)), ct);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.RequestEntityTooLarge), (read.StatusCode, refused.StatusCode));
        var problem = JsonNode.Parse(await refused.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(("body", "SIZE"), ((string?)problem["errors"]![0]!["parameter"], (string?)problem["errors"]![0]!["problem"]));
        Assert.DoesNotContain(log.Entries, e => e.Contains("5F35", StringComparison.Ordinal) || e.Contains('張', StringComparison.Ordinal));
    }
}
