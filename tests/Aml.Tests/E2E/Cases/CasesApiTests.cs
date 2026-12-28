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
    public async Task A_case_is_queued_with_202_where_to_ask_and_a_repeat_answers_the_same_case(bool json)
    {
        var files = GoldenCaseFiles.Read("GC-11");
        var reference = $"created-{json}";
        Task<HttpResponseMessage> Post() => json ? PostJsonAsync(reference, files) : _client.PostAsync("/api/v1/cases", CaseForm(reference, reference, files), Ct);

        using var created = await Post();
        var queued = await Task.FromResult(created).JsonAsync(HttpStatusCode.Accepted);
        var caseId = queued.At("caseId")!;
        Assert.Equal(("OPEN", "RUNNING", $"/api/v1/cases/{caseId}"), (queued.At("status"), queued.At("progress/state"), created.Headers.Location?.OriginalString));
        Assert.Equal(("IN_REVIEW", "1", null), await _client.FinishedCaseAsync(caseId) is var done ? (done.At("status"), done.At("currentRevision"), done.At("progress/problem")) : default);
        var again = await _client.AnalysedAsync(Post());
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

        var revision = await RevisionAsync(await _client.AnalysedIdAsync(PostJsonAsync("empty-document-key", files)), 1);

        Assert.Equal(("REVIEW", "REVIEW"), (revision.At("result/alerts/0/identity/decision"), revision.At("result/alerts/0/pairResult")));
        Assert.Null(revision.At("result/alerts/1"));
    }

    [Fact]
    public async Task A_direct_match_is_stored_and_published_as_a_hit()
    {
        var summary = await _client.AnalysedAsync(PostJsonAsync("direct-match", DirectMatch()));
        Assert.Equal(("HIT", "IN_REVIEW"), (summary.At("result"), summary.At("status")));
        var caseId = summary.At("caseId")!;

        var revision = await RevisionAsync(caseId, 1);
        var alert = Assert.Single(revision.NodeAt("result/alerts")!.AsArray());
        Assert.Equal(("MATCH", "HIT", null, null, "26"),
            (alert.At("identity/decision"), alert.At("pairResult"), alert.At("identity/stage3Row"), alert.At("reviewPriority"), revision.At("result/schemaVersion")));
        Assert.Equal(["DIRECT_DOCUMENT_MATCH", "UNIQUE_IDENTIFIER_AGREEMENT"], alert.Texts("identity/reasonCodes"));
        Assert.Equal(("1", "9"), (revision.At("quality/alerts"), revision.At("quality/comparisonCells")));
        var explained = Assert.Single(revision.NodeAt("explanation/alerts")!.AsArray());
        Assert.Equal(("true", "ON_LIST"), (explained.At("disposition/advisory"), explained.At("disposition/recommendation")));
        Assert.Equal(["ART22_IDENTITY_MATCH"], explained.Texts("disposition/reasonCodes"));
        Assert.Contains("是同一人（MATCH），名單與受檢對象的證件號碼、類型及發證國相符", explained.At("summary/conclusion"), StringComparison.Ordinal);
        Assert.Contains("系統判定身分，由人員決定處置。", explained.At("summary/conclusion"), StringComparison.Ordinal);
        var evidence = Assert.Single((await _client.GetNodeAsync($"/api/v1/cases/{caseId}/alerts/1?view=summary"))["decisiveEvidence"]!.AsArray());
        Assert.Equal(("IDENTITY_DOCUMENT", "EXACT", "UNIQUE"), (evidence.At("group"), evidence.At("status"), evidence.At("strength")));
    }

    [Fact]
    public async Task A_related_party_s_alert_carries_its_condition_priority_and_the_digest_of_its_news()
    {
        var revision = await RevisionAsync(await _client.AnalysedIdAsync(PostJsonAsync("outputs-gc12", GoldenCaseFiles.Read("GC-12"))), 1);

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
        var caseId = await _client.AnalysedIdAsync(PostJsonAsync("reanalysis", files));
        async Task<JsonNode> Again()
        {
            var queued = await _client.PostAsync($"/api/v1/cases/{caseId}/analyses", Form(files), Ct).JsonAsync(HttpStatusCode.Accepted);
            return await _client.FinishedCaseAsync(queued.At("caseId")!);
        }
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
    public async Task The_changes_feed_names_each_finished_case_in_order_and_a_resume_with_nothing_left_queues_nothing()
    {
        await using var bank = new ApiHost();
        using var client = bank.CreateClient();
        async Task<(string Cursor, JsonArray Items)> ReadAsync(string after, int pageSize = 2) =>
            await client.GetNodeAsync($"/api/v1/cases/changes?after={after}&pageSize={pageSize}") is var page ? ((string)page["cursor"]!, page["items"]!.AsArray()) : default;
        var (start, none) = await ReadAsync("");
        Assert.Equal(("0", 0), (start, none.Count));
        var ids = new List<string>();
        foreach (var gc in new List<string> { "GC-11", "GC-12", "GC-03" })
            ids.Add((await client.FinishedCaseAsync(await client.AnalysedIdAsync(client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = "s-feed", triggerEventId = gc, files = GoldenCaseFiles.Read(gc) }, Ct)))).At("caseId")!);

        var (middle, first) = await ReadAsync(start);
        var (end, rest) = await ReadAsync(middle);

        Assert.Equal(ids, first.Concat(rest).Select(i => i.At("caseId")!));
        Assert.Equal(["caseId", "triggerEventId", "result", "revision", "finishedAt"], first[0]!.AsObject().Select(p => p.Key));
        Assert.Equal(("GC-11", "1"), (first[0].At("triggerEventId"), first[0].At("revision")));
        Assert.Equal("FINISHED", (await client.PostAsync($"/api/v1/cases/{ids[0]}/resume", null, Ct).JsonAsync()).At("progress/state"));
        var (caughtUp, nothing) = await ReadAsync(end);
        Assert.Equal((end, 0), (caughtUp, nothing.Count));
    }
}
