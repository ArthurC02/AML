using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Aml.Services.PartiesAndLists;

namespace Aml.Tests.E2E.PartiesAndLists;

[EndToEnd(typeof(ListService))]
public sealed class ListsApiTests(ApiHost api) : IClassFixture<ApiHost>
{

    private const string ProfileName = "名單資料_90000011.txt";

    private static MultipartFormDataContent Files(params (string Name, string Content)[] files)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, content) in files) form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(content)), "files", name);
        return form;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r, CancellationToken ct)
    {
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>(ct))!;
    }

    [Fact]
    public async Task An_import_names_the_file_it_read_as_Big5()
    {
        var ct = TestContext.Current.CancellationToken;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        static string Profile(string id) => $"Profile_ID:\t{id}\n主要名稱:\n1\t張文華\n";
        var form = Files(("名單資料_90000501.txt", Profile("90000501")));
        form.Add(new ByteArrayContent(Encoding.GetEncoding(950).GetBytes(Profile("90000502"))), "files", "名單資料_90000502.txt");

        var report = await Json(await api.CreateClient().PostAsync("/api/v1/profiles/import", form, ct), ct);

        Assert.Equal((2, "[\"名單資料_90000502.txt\"]"), (report.GetProperty("profiles").GetArrayLength(), report.GetProperty("encodingFallback").GetRawText()));
    }

    [Fact]
    public async Task A_changed_profile_gets_a_new_version_and_leaves_the_cases_that_used_it_alone()
    {
        var ct = TestContext.Current.CancellationToken;
        var http = api.CreateClient();
        var caseFiles = GoldenCaseFiles.Read("GC-11").Select(f => (f.Key, f.Value)).ToArray();
        var caseId = await CreatedCase(http, caseFiles, ct);
        var original = caseFiles.Single(f => f.Item1 == ProfileName).Item2;
        await AssertTheSameContentIsOneVersion(http, original, ct);

        var updated = original.Replace("Date of Birth\t1973", "Date of Birth\t1973/6/12", StringComparison.Ordinal);
        var refresh = await Json(await http.PostAsync("/api/v1/profiles/import", Files((ProfileName, updated)), ct), ct);
        Assert.Equal(2, refresh.GetProperty("profiles")[0].GetProperty("version").GetInt32());
        var c = await Json(await http.GetAsync($"/api/v1/cases/{caseId}", ct), ct);
        Assert.Equal(1, c.GetProperty("case").GetProperty("currentRevision").GetInt32());
        var versions = await Json(await http.GetAsync("/api/v1/profiles/DJ:90000011/versions", ct), ct);
        Assert.Equal(2, versions.GetArrayLength());

        await AssertFoundByAnAlias(http, ct);
        await AssertReadAsSummaryInFullAndByVersion(http, ct);
        await AssertOneCandidate(http, caseId, ct);
    }

    private static async Task<string?> CreatedCase(HttpClient http, (string, string)[] caseFiles, CancellationToken ct)
    {
        var create = Files(caseFiles);
        create.Add(new StringContent("subject-11"), "subjectRef");
        create.Add(new StringContent("event-11"), "triggerEventId");
        var created = await http.PostAsync("/api/v1/cases", create, ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("caseId").GetString();
    }

    private static async Task AssertTheSameContentIsOneVersion(HttpClient http, string original, CancellationToken ct)
    {
        var first = await Json(await http.PostAsync("/api/v1/profiles/import", Files((ProfileName, original)), ct), ct);
        Assert.Equal(1, first.GetProperty("profiles")[0].GetProperty("version").GetInt32());
        Assert.Equal(("90000011", "DJ:90000011"), (first.GetProperty("profiles")[0].GetProperty("profileId").GetString(), first.GetProperty("profiles")[0].GetProperty("profileKey").GetString()));
        Assert.Equal(["profiles", "rejected", "encodingFallback"], first.EnumerateObject().Select(p => p.Name));

        var again = await Json(await http.PostAsync("/api/v1/profiles/import", Files((ProfileName, original)), ct), ct);
        Assert.False(again.GetProperty("profiles")[0].GetProperty("changed").GetBoolean());
    }

    private static async Task AssertFoundByAnAlias(HttpClient http, CancellationToken ct)
    {
        var search = await Json(await http.PostAsJsonAsync("/api/v1/profiles/search", new { name = "鍾仁聲" }, ct), ct);
        Assert.Equal(("DJ:90000011", "90000011", "EXACT_ALIAS"), (search[0].GetProperty("profileKey").GetString(), search[0].GetProperty("profileId").GetString(), search[0].GetProperty("route").GetString()));
    }

    private static async Task AssertReadAsSummaryInFullAndByVersion(HttpClient http, CancellationToken ct)
    {
        var direct = await Json(await http.GetAsync("/api/v1/profiles/DJ:90000011?view=summary", ct), ct);
        Assert.Equal((2, "DJ:90000011"), (direct.GetProperty("version").GetInt32(), direct.GetProperty("profileKey").GetString()));
        Assert.Equal("/api/v1/profiles/90000011?version=2&view=full", direct.GetProperty("full").GetString());
        Assert.Equal(
            ["profileId", "profileKey", "version", "latestVersion", "contentHash", "capturedAt", "recordType", "gender", "names",
                "citizenship", "categories", "keywords", "roles", "officialList", "furtherOfficialLists", "findings", "full"],
            direct.EnumerateObject().Select(p => p.Name));
        var full = await Json(await http.GetAsync(direct.GetProperty("full").GetString(), ct), ct);
        Assert.Equal(full.GetRawText(), (await Json(await http.GetAsync("/api/v1/profiles/DJ:90000011", ct), ct)).GetRawText());
        Assert.Equal(direct.GetProperty("names").GetRawText(), full.GetProperty("profile").GetProperty("names").GetRawText());
        Assert.Equal(1973, full.GetProperty("profile").GetProperty("datesOfBirth")[0].GetProperty("year").GetInt32());
        Assert.Equal(1, (await Json(await http.GetAsync("/api/v1/profiles/90000011?version=1", ct), ct)).GetProperty("version").GetInt32());
    }

    private static async Task AssertOneCandidate(HttpClient http, string? caseId, CancellationToken ct)
    {
        var controlled = await Json(await http.GetAsync($"/api/v1/cases/{caseId}/candidates", ct), ct);
        Assert.Equal(1, controlled.GetArrayLength());
        Assert.Equal(("DJ:90000011", "90000011"), (controlled[0].GetProperty("profileKey").GetString(), controlled[0].GetProperty("profileId").GetString()));
    }

    [Fact]
    public async Task A_search_without_a_name_is_an_invalid_request()
    {
        var ct = TestContext.Current.CancellationToken;
        var missing = await api.CreateClient().PostAsJsonAsync("/api/v1/profiles/search", new { }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal("/api/v1/codes/INVALID_REQUEST", (await missing.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("type").GetString());
    }

    [Fact]
    public async Task The_same_profile_as_text_and_as_html_is_one_version()
    {
        var ct = TestContext.Current.CancellationToken;
        var http = api.CreateClient();
        await http.PostAsync("/api/v1/profiles/import", Files(("名單資料_123.txt", "Profile_ID:\t123\nGender:\tMale\n")), ct);
        var html = await Json(await http.PostAsync("/api/v1/profiles/import", Files(("名單資料_123.html",
            "<html><body><table><tr><td>Profile_ID</td><td>123</td></tr><tr><td>Gender</td><td>Male</td></tr></table></body></html>")), ct), ct);
        Assert.Equal(1, html.GetProperty("profiles")[0].GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task The_merges_name_those_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var merges = await Json(await api.CreateClient().GetAsync("/api/v1/profiles/merges", ct), ct);
        Assert.Equal(JsonValueKind.Array, merges.GetProperty("rejected").ValueKind);
    }
}
