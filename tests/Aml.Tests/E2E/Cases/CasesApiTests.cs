using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.Search;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Tests.Synthetic;
using static Aml.Tests.ApiCalls;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseService), typeof(StoredCases))]
public sealed class CasesApiTests(ApiHost api) : IClassFixture<ApiHost>, IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly HttpClient _client = api.CreateClient();

    public void Dispose() => _client.Dispose();

    private Task<HttpResponseMessage> PostJsonAsync(string reference, IReadOnlyDictionary<string, string> files) =>
        _client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = reference, triggerEventId = reference, files }, Ct);

    private Task<JsonNode> RevisionAsync(string caseId, int number) => _client.GetNodeAsync($"/api/v1/cases/{caseId}/revisions/{number}");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_case_is_created_with_201_and_a_repeat_returns_it_with_200(bool json)
    {
        var files = GoldenCaseFiles.Read("GC-11");
        var reference = $"created-{json}";
        Task<HttpResponseMessage> Post() => json ? PostJsonAsync(reference, files) : _client.PostAsync("/api/v1/cases", CaseForm(reference, reference, files), Ct);

        using var created = await Post();
        var summary = await Task.FromResult(created).JsonAsync(HttpStatusCode.Created);
        var caseId = summary.At("caseId")!;
        Assert.Equal(("IN_REVIEW", "1", $"/api/v1/cases/{caseId}"), (summary.At("status"), summary.At("currentRevision"), created.Headers.Location?.OriginalString));
        using var repeated = await Post();
        Assert.Null(repeated.Headers.Location);
        var again = await Task.FromResult(repeated).JsonAsync();
        Assert.Equal((caseId, "1"), (again.At("caseId"), again.At("currentRevision")));

        var revision = await RevisionAsync(caseId, 1);
        Assert.Equal("PROBABLE_MATCH", revision.At("result/alerts/0/identity/decision"));
        Assert.Equal("score-proposal-0.4", revision.At("lineage/scorePolicyVersion"));
        var behindLogin = TxtCaseReader.ReadFiles(files).ProfileNewsUrls().Select(url => new RequestedDocument(DocumentId.Of(url), null, DocumentOutcome.DocumentNotRead));
        files = new(files) { [Contracts.Cases.CaseFiles.RequestedDocuments.FileName] = Contracts.Cases.CaseFiles.RequestedDocuments.Write([.. behindLogin]) };
        Assert.Equal(files.Select(f => (f.Key, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(f.Value))))).ToHashSet(),
            revision.NodeAt("lineage/inputFiles")!.AsArray().Select(f => (f.At("name")!, f.At("sha256")!)).ToHashSet());
    }

    private static Dictionary<string, string> DirectMatch() => new(SyntheticCaseGenerator.Adversarial().First(c => c.Candidates[0].Tags.Contains("adv:C_NO_LIST_DOB")).Files);

    [Fact]
    public async Task Punctuation_only_document_numbers_do_not_trigger_an_automatic_match()
    {
        var number = SyntheticCaseGenerator.Adversarial().First(c => c.Candidates[0].Tags.Contains("adv:C_NO_LIST_DOB")).Subject.IdentificationNumber!;
        var files = DirectMatch().ToDictionary(f => f.Key,
            f => f.Value.Replace($"證件號碼\n{number}\n", "證件號碼\n///\n", StringComparison.Ordinal).Replace($"\t{number}\t", "\t...\t", StringComparison.Ordinal));
        Assert.Single(files.Values, v => v.Contains("證件號碼\n///\n", StringComparison.Ordinal));
        Assert.Single(files.Values, v => v.Contains("\t...\t", StringComparison.Ordinal));

        var revision = await RevisionAsync(await PostJsonAsync("empty-document-key", files).CreatedIdAsync(), 1);

        Assert.Equal(("REVIEW", "REVIEW"), (revision.At("result/alerts/0/identity/decision"), revision.At("result/alerts/0/pairResult")));
        Assert.Null(revision.At("result/alerts/1"));
    }

    [Fact]
    public async Task A_direct_match_is_stored_and_published_as_a_hit()
    {
        var summary = await PostJsonAsync("direct-match", DirectMatch()).JsonAsync(HttpStatusCode.Created);
        Assert.Equal(("HIT", "IN_REVIEW"), (summary.At("result"), summary.At("status")));
        var caseId = summary.At("caseId")!;

        var revision = await RevisionAsync(caseId, 1);
        var alert = Assert.Single(revision.NodeAt("result/alerts")!.AsArray());
        Assert.Equal(("MATCH", "HIT", null, null, "25"),
            (alert.At("identity/decision"), alert.At("pairResult"), alert.At("identity/stage3Row"), alert.At("reviewPriority"), revision.At("result/schemaVersion")));
        Assert.Equal(["DIRECT_DOCUMENT_MATCH", "UNIQUE_IDENTIFIER_AGREEMENT"], alert.Texts("identity/reasonCodes"));
        Assert.Equal(("1", "9"), (revision.At("quality/alerts"), revision.At("quality/comparisonCells")));
        var explained = Assert.Single(revision.NodeAt("explanation/alerts")!.AsArray());
        Assert.Equal(("true", "ON_LIST"), (explained.At("disposition/advisory"), explained.At("disposition/recommendation")));
        Assert.Equal(["ART22_IDENTITY_MATCH"], explained.Texts("disposition/reasonCodes"));
        Assert.Contains("是同一人（MATCH），名單與受檢對象的證件號碼、類型及發證國相符", explained.At("summary/conclusion"), StringComparison.Ordinal);
        Assert.Contains("系統判定身分，由人員決定處置。", explained.At("summary/conclusion"), StringComparison.Ordinal);
        var evidence = Assert.Single((await _client.GetNodeAsync($"/api/v1/cases/{caseId}/alerts/1?view=summary"))["decisiveEvidence"]!.AsArray());
        Assert.Equal(("DOCUMENT", "EXACT", "UNIQUE"), (evidence.At("group"), evidence.At("status"), evidence.At("strength")));
    }

    [Fact]
    public async Task A_related_party_s_alert_carries_its_condition_priority_and_the_digest_of_its_news()
    {
        var revision = await RevisionAsync(await PostJsonAsync("outputs-gc12", GoldenCaseFiles.Read("GC-12")).CreatedIdAsync(), 1);

        var alert = Assert.Single(revision.NodeAt("result/alerts")!.AsArray());
        var condition = Assert.Single(alert!["conditions"]!.AsArray());
        Assert.Equal(("ADVERSE_MEDIA", "HIT", "CATEGORY_MAPPING", "INDICTED", "STAGE_KEYWORD", null),
            (condition.At("type"), condition.At("status"), condition.At("basis"), condition.At("legalStage"), condition.At("legalStageBasis"), condition.At("stageReaders")));
        Assert.Equal(("REVIEW", "REVIEW", "LOW"), (alert.At("identity/decision"), alert.At("pairResult"), alert.At("reviewPriority")));
        Assert.Equal(["SUBJECT_KEY_DATA_MISSING"], alert.Texts("pairReasonCodes"));
        Assert.Equal(["NO_NON_PREREQUISITE_SUPPORT", "NO_BILATERAL_DIRECT_IDENTIFIER"], alert.Texts("identity/reasonCodes"));
        Assert.Empty(condition.Texts("reasonCodes"));

        var explained = revision.NodeAt("explanation/alerts/0");
        var digest = Assert.Single(explained!["newsDigests"]!.AsArray());
        var cited = Assert.Single(explained["sources"]!.AsArray(), s => s.At("attachedToProfile") == "true" && s.At("usedFor") == "LEGAL_STAGE");
        Assert.Equal(("true", cited.At("ref"), "PROFILE_NAME"), (explained.At("attachedNews"), digest.At("sourceRef"), digest.At("people/0/match")));
        Assert.Contains($"[{digest.At("sourceRef")}]", digest.At("summary/0"), StringComparison.Ordinal);
        Assert.Contains(digest.At("people/0/name")!, alert.Texts("profile/names"));
        var events = digest!["events"]!.AsArray();
        Assert.Contains(events, v => (v.At("type"), v.At("certainty"), v.At("requestedPenalty")) == ("INDICTMENT", "STATED", "十八年"));
        Assert.DoesNotContain(events, v => v.At("type") == "CONVICTION" || v.At("penalty") is not null);
        Assert.All(events, v => Assert.Equal(v.At("actor") is null, v.At("actorBlank") is "NOT_NAMED" or "UNRESOLVED"));
        Assert.Equal(events.Any(v => v.At("actorBlank") == "UNRESOLVED"), digest.Texts("summary").Any(l => l.StartsWith("對象待核，請看原文", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Reanalysis_lists_changes_from_the_previous_revision_and_leaves_the_earlier_ones_as_they_were()
    {
        var files = GoldenCaseFiles.Read("GC-11");
        var caseId = await PostJsonAsync("reanalysis", files).CreatedIdAsync();
        Task<JsonNode> Again() => _client.PostAsync($"/api/v1/cases/{caseId}/analyses", Form(files), Ct).JsonAsync();
        var first = await RevisionAsync(caseId, 1);

        Assert.Equal("2", (await Again()).At("currentRevision"));
        Assert.Empty((await RevisionAsync(caseId, 2)).NodeAt("explanation/changesFromPreviousRevision")!.AsArray());
        var profile = files.Keys.Single(n => n.StartsWith("名單資料", StringComparison.Ordinal));
        files[profile] = files[profile].Replace("1\tDate of Birth\t1973", "1\tDate of Birth\t1960", StringComparison.Ordinal).Replace("2\tDate of Birth\t1972", "2\tDate of Birth\t1960", StringComparison.Ordinal);
        await Again();

        var changes = (await RevisionAsync(caseId, 3)).NodeAt("explanation/changesFromPreviousRevision")!.AsArray().Select(c => (c.At("kind"), c.At("from"), c.At("to"))).ToList();
        Assert.Contains(("IDENTITY_CHANGED", "PROBABLE_MATCH", "NO_MATCH"), changes);
        Assert.Contains(("RESULT_CHANGED", "REVIEW", "NO_HIT"), changes);
        Assert.Equal(first.ToJsonString(), (await RevisionAsync(caseId, 1)).ToJsonString());
        Assert.Equal("PROBABLE_MATCH", (await RevisionAsync(caseId, 2)).At("result/alerts/0/identity/decision"));
    }

    [Fact]
    public async Task Batch_runs_items_in_the_background_with_lineage_to_each_case()
    {
        static object Item(string gc) => new { subjectRef = "batch-" + gc, triggerEventId = "batch-" + gc, files = GoldenCaseFiles.Read(gc) };
        var batchId = (await _client.PostAsJsonAsync("/api/v1/batches", new[] { Item("GC-11"), Item("GC-12") }, Ct).JsonAsync(HttpStatusCode.Accepted)).At("batchId");

        var summary = await _client.UntilAsync($"/api/v1/batches/{batchId}", b => b.At("succeeded") == "2");
        Assert.Empty(summary["items"]!.AsArray());
        var page = await _client.GetNodeAsync($"/api/v1/batches/{batchId}?view=full&pageSize=1");
        var rest = await _client.GetNodeAsync($"/api/v1/batches/{batchId}?view=full&pageSize=1&pageToken={page.At("nextPageToken")}");
        Assert.Null(rest.At("nextPageToken"));
        Assert.Equal(2, (await _client.GetNodeAsync($"/api/v1/batches/{batchId}?status=SUCCEEDED"))["items"]!.AsArray().Count);
        JsonNode[] both = [Assert.Single(page["items"]!.AsArray())!, Assert.Single(rest["items"]!.AsArray())!];
        Assert.Equal(2, both.Select(i => i.At("jobId")).Distinct().Count());
        Assert.All(both, i => Assert.Equal("1", i.At("analysisRevision")));
        foreach (var item in both) Assert.Equal("IN_REVIEW", (await _client.GetNodeAsync($"/api/v1/cases/{item.At("caseId")}")).At("case/status"));
    }
}
