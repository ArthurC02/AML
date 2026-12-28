using System.Net;
using System.Net.Http.Json;
using Aml.Services.Cases.Intake;
using static Aml.Tests.ApiCalls;
using static Aml.Tests.ListSearchFiles;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseListSearch))]
public sealed class ListSearchApiTests(ApiHost api) : IClassFixture<ApiHost>, IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly HttpClient _http = api.CreateClient();

    public void Dispose() => _http.Dispose();

    private Task<System.Text.Json.Nodes.JsonNode> ImportAsync(string id, string text) => _http.PostAsync("/api/v1/profiles/import", Form(new Dictionary<string, string> { [FileName(id)] = text }), Ct).JsonAsync();

    private async Task<List<(string? Key, string? Decision)>> AlertsAsync(string caseId, int revision = 1) =>
        [.. (await _http.GetNodeAsync($"/api/v1/cases/{caseId}/revisions/{revision}")).NodeAt("result/alerts")!.AsArray().Select(h => (h.At("profile/profileKey"), h.At("identity/decision")))];

    private Task<HttpResponseMessage> PostAsync(string reference, Dictionary<string, string> files, bool searchList) =>
        _http.PostAsJsonAsync("/api/v1/cases", new { subjectRef = reference, triggerEventId = reference, files, searchList }, Ct);

    private Task<HttpResponseMessage> BatchAsync(string reference, Dictionary<string, string> files) =>
        _http.PostAsJsonAsync("/api/v1/batches", new[] { new { subjectRef = reference, triggerEventId = reference, files, searchList = true } }, Ct);

    [Fact]
    public async Task A_multipart_case_asking_for_the_search_has_the_profile_holding_its_document_as_an_alert()
    {
        await ImportAsync("801", Profile("801", ["張文華"], ["Wen-hua|Chang"], NationalId));
        var files = Case("張文華", "CHANG WEN HUA", NationalId);

        var problem = await _http.PostAsync("/api/v1/cases", CaseForm("s-form", "e-form", files, ("searchList", "maybe")), Ct).JsonAsync(HttpStatusCode.BadRequest);
        Assert.Equal(("/api/v1/codes/INVALID_REQUEST", "searchList"), (problem.At("type"), problem.At("errors/0/parameter")));

        var caseId = await _http.PostAsync("/api/v1/cases", CaseForm("s-form", "e-form", files, ("searchList", "true")), Ct).CreatedIdAsync();
        Assert.Equal([("DJ:801", "MATCH")], await AlertsAsync(caseId));
        var found = (await _http.GetNodeAsync($"/api/v1/cases/{caseId}/candidates?source=search"))[0];
        Assert.Equal(("DJ:801", "DOCUMENT", "INDEX_SEARCH"), (found.At("profileKey"), found.At("route"), found.At("mode")));
    }

    [Fact]
    public async Task A_json_case_without_the_search_has_no_alerts_and_a_batch_item_with_it_has_the_namesake()
    {
        await ImportAsync("811", Profile("811", ["王建宏"], []));
        var plain = await _http.PostAsJsonAsync("/api/v1/cases", new { subjectRef = "s-json", triggerEventId = "e-json", files = Case("王建宏") }, Ct).CreatedIdAsync();
        Assert.Empty(await AlertsAsync(plain));

        var item = await _http.FinishedBatchItemAsync((await BatchAsync("s-batch", Case("王建宏")).JsonAsync(HttpStatusCode.Accepted)).At("batchId")!);

        Assert.Equal(["DJ:811"], (await AlertsAsync(item.At("caseId")!)).Select(h => h.Key));
    }

    [Fact]
    public async Task A_json_case_with_the_search_has_its_namesake_and_a_reanalysis_searches_the_list_again_only_when_asked()
    {
        await ImportAsync("821", Profile("821", ["陳志明"], []));
        var files = Case("陳志明");
        var caseId = await PostAsync("s-json-search", files, searchList: true).CreatedIdAsync();
        Assert.Equal(["DJ:821"], (await AlertsAsync(caseId)).Select(h => h.Key));

        await ImportAsync("822", Profile("822", ["陳志明"], []));
        await _http.PostAsync($"/api/v1/cases/{caseId}/analyses", Form(files, ("searchList", "true")), Ct).JsonAsync();
        Assert.Equal(["DJ:821", "DJ:822"], (await AlertsAsync(caseId, 2)).Select(h => h.Key).Order(StringComparer.Ordinal));
        await _http.PostAsync($"/api/v1/cases/{caseId}/analyses", Form(files), Ct).JsonAsync();
        Assert.Empty(await AlertsAsync(caseId, 3));
        Assert.Null((await _http.GetNodeAsync($"/api/v1/cases/{caseId}/revisions/3")).At("result/retrieved"));
    }

    [Fact]
    public async Task With_the_search_a_file_for_a_profile_outside_the_table_is_refused_on_every_entry_point()
    {
        await ImportAsync("831", Profile("831", ["黃美華"], []));
        var files = Case("黃美華");
        var caseId = await PostAsync("s-steer", files, searchList: false).CreatedIdAsync();
        files[FileName("831")] = Profile("831", ["黃美華"], [], dob: "1950/1/1");

        Task<HttpResponseMessage>[] answers =
        [
            _http.PostAsync("/api/v1/cases", CaseForm("s-steer", "e-form", files, ("searchList", "true")), Ct),
            PostAsync("s-steer-json", files, searchList: true),
            BatchAsync("s-steer-batch", files),
            _http.PostAsync($"/api/v1/cases/{caseId}/analyses", Form(files, ("searchList", "true")), Ct),
        ];
        foreach (var answer in answers)
        {
            var problem = await answer.JsonAsync(HttpStatusCode.BadRequest);
            Assert.Equal(("/api/v1/codes/INPUT_UNREADABLE", FileName("831"), "NOT_IN_CASE_TABLE"), (problem.At("type"), problem.At("errors/0/file"), problem.At("errors/0/problem")));
        }
    }

    [Fact]
    public async Task A_batch_item_asking_for_the_search_whose_files_cannot_be_read_is_queued_and_dead_letters_as_invalid_input()
    {
        var submitted = await BatchAsync("s-bad", new() { ["案件資訊.txt"] = "x", ["客戶-背景資料.txt"] = "x" }).JsonAsync(HttpStatusCode.Accepted);
        var item = await _http.FinishedBatchItemAsync(submitted.At("batchId")!);
        Assert.Equal(("DEAD_LETTER", "INVALID_INPUT"), (item.At("status"), item.At("errorCode")));
    }
}
