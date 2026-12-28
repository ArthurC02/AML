using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.Cases.Codes;
using Aml.Services.Cases;
using static Aml.Tests.ApiCalls;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseService))]
public sealed class CaseRefusalsApiTests(ApiHost api) : IClassFixture<ApiHost>, IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly HttpClient _client = api.CreateClient();

    public void Dispose() => _client.Dispose();

    private static async Task<JsonNode> ProblemAsync(Task<HttpResponseMessage> answer, string code)
    {
        using var response = await answer;
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(["nosniff"], response.Headers.GetValues("X-Content-Type-Options"));
        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal(($"/api/v1/codes/{code}", (int)response.StatusCode, CodeCatalog.Find(code)!.Name), (problem.At("type"), (int)problem["status"]!, problem.At("title")));
        Assert.NotEmpty(problem["detail"]!.GetValue<string>());
        Assert.NotEmpty(problem["fix"]!.GetValue<string>());
        Assert.IsType<JsonArray>(problem["errors"]);
        return problem;
    }

    private Task<JsonNode> RefusedAsync(string code, params (string Name, string Text)[] files)
    {
        var form = new MultipartFormDataContent { { new StringContent("s"), "subjectRef" }, { new StringContent("t"), "triggerEventId" } };
        foreach (var (name, text) in files) form.Add(new StringContent(text), "files", name);
        return ProblemAsync(_client.PostAsync("/api/v1/cases", form, Ct), code);
    }

    [Fact]
    public async Task An_upload_is_refused_naming_the_file_and_what_is_wrong_with_it()
    {
        Assert.Equal("evil.exe", (await RefusedAsync("UNSUPPORTED_FILE", ("evil.exe", "x"))).At("errors/0/file"));
        Assert.Equal("x.exe", (await RefusedAsync("UNSUPPORTED_FILE", (@"C:\Users\someone\Desktop\x.exe", "x"))).At("errors/0/file"));
        var missing = await RefusedAsync("INPUT_INCOMPLETE", ("notes.txt", "x"));
        Assert.Equal(("案件資訊.txt", "MISSING"), (missing.At("errors/0/file"), missing.At("errors/0/problem")));
        Assert.Equal("DUPLICATE", (await RefusedAsync("INPUT_INCOMPLETE", ("案件資訊.txt", "x"), ("案件資訊_2.txt", "x"))).At("errors/0/problem"));
    }

    [Theory]
    [InlineData("a/名單資料_1.txt", "b/名單資料_1.txt")]
    [InlineData(@"C:\a\名單資料_1.txt", "名單資料_1.txt")]
    [InlineData("Notes.txt", "notes.TXT")]
    public async Task Two_uploaded_files_of_one_name_are_refused(string first, string second) => await RefusedAsync("UNSUPPORTED_FILE", (first, "x"), (second, "y"));

    private static object Item(Dictionary<string, string> files, string subjectRef = "s") => new { subjectRef, triggerEventId = "t", files };

    private Task<JsonNode> RefusedJsonAsync(string code, object body) => ProblemAsync(_client.PostAsJsonAsync("/api/v1/cases", body, Ct), code);

    [Fact]
    public async Task A_json_case_is_refused_for_a_file_name_or_reference_it_may_not_have()
    {
        await RefusedJsonAsync("UNSUPPORTED_FILE", Item(new() { ["d/a.txt"] = "x" }));
        await RefusedJsonAsync("UNSUPPORTED_FILE", Item(new() { ["A.txt"] = "x", ["a.TXT"] = "y" }));
        await RefusedJsonAsync("UNSUPPORTED_FILE", Item(new() { [DocumentSnapshots.FoundFileName(DocumentId.Parse(new string('a', 64)))] = "{}" }));
        Assert.Equal("subjectRef", (await RefusedJsonAsync("INVALID_REQUEST", Item(new() { ["a.txt"] = "x" }, new string('s', 129)))).At("errors/0/parameter"));
        var mixed = await RefusedJsonAsync("INVALID_REQUEST", Item(new() { ["a.exe"] = "x" }, new string('s', 129)));
        Assert.Equal(("subjectRef", "a.exe", "TYPE"), (mixed.At("errors/0/parameter"), mixed.At("errors/1/file"), mixed.At("errors/1/problem")));
        var batch = await ProblemAsync(_client.PostAsJsonAsync("/api/v1/batches", new[] { Item(new() { ["A.txt"] = "x", ["a.txt"] = "y" }) }, Ct), "INVALID_REQUEST");
        Assert.Equal("0", batch.At("errors/0/item"));
    }

    [Fact]
    public async Task An_answer_of_the_api_is_not_stored_and_the_health_check_has_no_header_of_it()
    {
        using var codes = await _client.GetAsync("/api/v1/codes", Ct);
        Assert.Equal((HttpStatusCode.OK, true), (codes.StatusCode, codes.Headers.CacheControl?.NoStore));
        using var health = await _client.GetAsync("/health", Ct);
        Assert.Equal(("Healthy", false), (await health.Content.ReadAsStringAsync(Ct), health.Headers.Contains("X-Content-Type-Options")));
    }

    [Theory]
    [InlineData("cases/unknown", "NOT_FOUND")]
    [InlineData("cases/unknown?view=summary", "NOT_FOUND")]
    [InlineData("cases/unknown?view=table", "INVALID_REQUEST")]
    [InlineData("cases/unknown/candidates", "NOT_FOUND")]
    [InlineData("cases/unknown/candidates?source=other", "INVALID_REQUEST")]
    [InlineData("cases/unknown/alerts/1", "NOT_FOUND")]
    [InlineData("cases/unknown/alerts/1?view=table", "INVALID_REQUEST")]
    [InlineData("cases/unknown/revisions", "NOT_FOUND")]
    [InlineData("cases/unknown/revisions/1", "NOT_FOUND")]
    [InlineData("cases/unknown/report", "NOT_FOUND")]
    [InlineData("cases/unknown/report?view=table", "INVALID_REQUEST")]
    [InlineData("cases/unknown/report?format=docx", "INVALID_REQUEST")]
    [InlineData("cases?subjectRef=s", "HTTP_ERROR", HttpStatusCode.MethodNotAllowed)]
    [InlineData("profiles/unknown", "NOT_FOUND")]
    [InlineData("profiles/unknown?view=detail", "INVALID_REQUEST")]
    [InlineData("profiles/unknown/versions", "NOT_FOUND")]
    [InlineData("batches/unknown", "NOT_FOUND")]
    [InlineData("batches/unknown?view=table", "INVALID_REQUEST")]
    [InlineData("batches/unknown?pageSize=0", "INVALID_REQUEST")]
    [InlineData("batches/unknown?pageSize=abc", "INVALID_REQUEST")]
    [InlineData("batches/unknown?status=1", "INVALID_REQUEST")]
    [InlineData("codes/NO_SUCH_CODE", "NOT_FOUND")]
    [InlineData("schemas/no-such-schema", "NOT_FOUND")]
    [InlineData("no-such-route", "NOT_FOUND")]
    [InlineData("../cases/unknown", "NOT_FOUND")]
    public async Task A_read_of_an_unknown_id_or_by_a_value_it_does_not_take_is_refused(string path, string code, HttpStatusCode? status = null)
    {
        var problem = await ProblemAsync(_client.GetAsync("/api/v1/" + path, Ct), code);
        Assert.Equal((int)(status ?? (code == "NOT_FOUND" ? HttpStatusCode.NotFound : HttpStatusCode.BadRequest)), (int)problem["status"]!);
    }

    [Theory]
    [InlineData("cases", """{"files":{"a.txt":"x"}}""")]
    [InlineData("cases", """{"subjectRef":"s","triggerEventId":"t","files":{}}""", "INVALID_REQUEST", "parameter", "files")]
    [InlineData("cases", """{"subjectRef":""")]
    [InlineData("cases", """{"subjectRef":"s","triggerEventId":"t","files":{"notes.txt":"x"}}""", "INPUT_INCOMPLETE")]
    [InlineData("cases/search", "{}")]
    [InlineData("cases/search", """{"triggerEventId":""}""")]
    [InlineData("cases/search", """{"subjectRef":"s","pageSize":101}""")]
    [InlineData("cases/search", """{"subjectRef":"s","pageSize":"abc"}""")]
    [InlineData("cases/search", """{"subjectRef":"s","pageToken":"bm90LWEtdG9rZW4"}""")]
    [InlineData("profiles/search", "{}")]
    [InlineData("profiles/search", """{"name":"x","top":0}""")]
    [InlineData("batches", "[]")]
    [InlineData("batches", "[null]", "INVALID_REQUEST", "item", "0")]
    [InlineData("batches", """[{"files":{"a.txt":"x"}}]""", "INVALID_REQUEST", "item", "0")]
    [InlineData("batches", """[{"subjectRef":" ","triggerEventId":"t","files":{"a.txt":"x"}}]""")]
    [InlineData("batches", """[{"subjectRef":"s","triggerEventId":"t","files":{}}]""")]
    [InlineData("batches", """[{"subjectRef":"s","triggerEventId":"t","files":{"a.exe":"x"}}]""")]
    [InlineData("batches", """[{"subjectRef":"s","triggerEventId":"t","files":{"a.txt":null}}]""", "INVALID_REQUEST", "item", "0")]
    public async Task A_json_body_that_lacks_or_breaks_a_field_is_refused(string path, string body, string code = "INVALID_REQUEST", string? names = null, string? value = null)
    {
        var problem = await ProblemAsync(_client.PostAsync("/api/v1/" + path, new StringContent(body, Encoding.UTF8, "application/json"), Ct), code);
        Assert.Equal("400", problem.At("status"));
        if (names is not null) Assert.Equal(value, problem.At("errors/0/" + names));
    }

    [Theory]
    [InlineData("no ids", "INVALID_REQUEST")]
    [InlineData("no files", "INVALID_REQUEST")]
    [InlineData("a field twice", "INVALID_REQUEST")]
    [InlineData("not a form", "INVALID_REQUEST")]
    [InlineData("unknown charset", "INVALID_REQUEST")]
    [InlineData("a file over 5 MB", "UNSUPPORTED_FILE")]
    public async Task A_form_or_body_that_cannot_be_read_as_a_case_is_refused(string scenario, string code)
    {
        Dictionary<string, string> file = new() { ["案件資訊.txt"] = scenario == "a file over 5 MB" ? new('x', (5 * 1024 * 1024) + 1) : "x" };
        HttpContent content = scenario switch
        {
            "no ids" => Form(file),
            "no files" => CaseForm("s", "t", new Dictionary<string, string>()),
            "a field twice" => CaseForm("s", "t", file, ("subjectRef", "b")),
            "not a form" => new StringContent("x", Encoding.UTF8, "multipart/form-data"),
            "unknown charset" => new StringContent("{}", System.Net.Http.Headers.MediaTypeHeaderValue.Parse("application/json; charset=foo")),
            _ => CaseForm("s", "t", file),
        };
        Assert.Equal("400", (await ProblemAsync(_client.PostAsync("/api/v1/cases", content, Ct), code)).At("status"));
    }

    [Fact]
    public async Task A_batch_item_over_the_size_an_unknown_case_or_batch_and_an_unknown_document_are_refused()
    {
        var oversize = await ProblemAsync(_client.PostAsJsonAsync("/api/v1/batches", new[] { Item(new() { ["a.txt"] = new('名', 2_000_000) }) }, Ct), "INVALID_REQUEST");
        Assert.Equal("0", oversize.At("errors/0/item"));
        await ProblemAsync(_client.PostAsync("/api/v1/batches/unknown/rerun", null, Ct), "NOT_FOUND");
        var files = GoldenCaseFiles.Read("GC-11");
        await ProblemAsync(_client.PostAsync("/api/v1/cases/unknown/analyses", Form(files), Ct), "NOT_FOUND");
        await ProblemAsync(_client.PostAsync("/api/v1/cases/unknown/analyses", Form(files, ("documentIds", new string('0', 64))), Ct), "DOCUMENT_UNUSABLE");
    }
}
