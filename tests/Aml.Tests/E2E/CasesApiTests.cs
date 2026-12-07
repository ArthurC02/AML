using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aml.Tests.GoldenCases;
using Aml.Tests.Synthetic;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.E2E;

public sealed class CasesApiTests(ApiHost api) : IClassFixture<ApiHost>
{

    private static MultipartFormDataContent Upload(string gc, string trigger, string? subject = null)
    {
        var form = Files(gc);
        form.Add(new StringContent(subject ?? "subject-" + gc), "subjectRef");
        form.Add(new StringContent(trigger), "triggerEventId");
        return form;
    }

    [Theory]
    [InlineData("GC-11", "IN_REVIEW", "PROBABLE_MATCH")]
    [InlineData("GC-12", "IN_REVIEW", "REVIEW")]
    [InlineData("GC-01", "CLOSED", "NO_MATCH")]
    public async Task Upload_creates_case_and_stores_analysis(string gc, string status, string identityDecision)
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = api.CreateClient();

        using var created = await client.PostAsync("/api/cases", Upload(gc, "evt-" + gc), ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var c = await created.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(status, c.GetProperty("status").GetString());
        Assert.Equal(1, c.GetProperty("currentRevision").GetInt32());

        var caseId = c.GetProperty("caseId").GetString();
        var revision = await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/revisions/1", ct);
        var hit = revision.GetProperty("result").GetProperty("hits")[0];
        Assert.Equal(identityDecision, hit.GetProperty("identity").GetProperty("decision").GetString());
        var first = revision.GetProperty("explanation").GetProperty("hits")[0];
        Assert.Equal(ComparisonFields, first.GetProperty("comparison").EnumerateArray().Select(r => r.GetProperty("field").GetString()));
        // pipeline-api-and-batch.md#explanation-contents: each decision in words, then its code in brackets.
        var conclusion = first.GetProperty("summary").GetProperty("conclusion").GetString()!;
        Assert.StartsWith("身分判斷：", conclusion, StringComparison.Ordinal);
        Assert.Contains($"（{identityDecision}，", conclusion, StringComparison.Ordinal);
        Assert.Contains("；對外結果：", conclusion, StringComparison.Ordinal);
        Assert.Contains($"（{hit.GetProperty("pairResult").GetString()}）", conclusion, StringComparison.Ordinal);
        // scoring-rule.md#explanation: the evidence score beside the decision, one row per evidence group; its version in the lineage.
        var score = first.GetProperty("evidenceScore");
        Assert.Equal(("score-proposal-0.4", "PROPOSED", "score-proposal-0.4"),
            (Str(score, "policyVersion"), Str(score, "approval"), Str(revision.GetProperty("lineage"), "scorePolicyVersion")));
        Assert.Equal(hit.GetProperty("identity").GetProperty("evidence").EnumerateObject().Count(), score.GetProperty("identity").GetProperty("items").GetArrayLength());

        // Same trigger and subject: the existing Case comes back with 200, no new revision.
        using var repeated = await client.PostAsync("/api/cases", Upload(gc, "evt-" + gc), ct);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Null(repeated.Headers.Location);
        var again = await repeated.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(caseId, again.GetProperty("caseId").GetString());
        Assert.Equal(1, again.GetProperty("currentRevision").GetInt32());
    }

    [Fact]
    public async Task Punctuation_only_document_numbers_do_not_trigger_an_automatic_match()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = api.CreateClient();
        var probe = SyntheticCaseGenerator.Adversarial().First(c => c.Candidates[0].Tags.Contains("adv:C_NO_LIST_DOB"));
        var number = probe.Subject.DocumentNumber!;
        var files = probe.Files.ToDictionary(f => f.Key,
            f => f.Value.Replace($"證件號碼\n{number}\n", "證件號碼\n///\n", StringComparison.Ordinal)
                .Replace($"\t{number}\t", "\t...\t", StringComparison.Ordinal));
        Assert.Single(files.Values, v => v.Contains("證件號碼\n///\n", StringComparison.Ordinal));
        Assert.Single(files.Values, v => v.Contains("\t...\t", StringComparison.Ordinal));
        using var created = await client.PostAsJsonAsync("/api/cases", new { subjectRef = "empty-document-key", triggerEventId = "empty-document-key", files }, ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var summary = await created.Content.ReadFromJsonAsync<JsonElement>(ct);
        var caseId = Str(summary, "caseId");
        var revision = await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/revisions/1", ct);
        var hit = Assert.Single(revision.GetProperty("result").GetProperty("hits").EnumerateArray());
        Assert.Equal(("REVIEW", "REVIEW"), (Str(hit.GetProperty("identity"), "decision"), Str(hit, "pairResult")));
    }

    [Fact]
    public async Task A_direct_match_is_stored_and_published_as_a_hit_in_the_views_and_workbook()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = api.CreateClient();
        var files = SyntheticCaseGenerator.Adversarial().First(c => c.Candidates[0].Tags.Contains("adv:C_NO_LIST_DOB")).Files;
        using var created = await client.PostAsJsonAsync("/api/cases", new { subjectRef = "direct-match", triggerEventId = "direct-match", files }, ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var summary = await created.Content.ReadFromJsonAsync<JsonElement>(ct);
        var caseId = Str(summary, "caseId");
        Assert.Equal(("HIT", "IN_REVIEW"), (Str(summary, "result"), Str(summary, "status")));
        var revision = await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/revisions/1", ct);
        var result = revision.GetProperty("result");
        var hit = Assert.Single(result.GetProperty("hits").EnumerateArray());
        var identity = hit.GetProperty("identity");
        Assert.Equal(("MATCH", "HIT", 14), (Str(identity, "decision"), Str(hit, "pairResult"), result.GetProperty("schemaVersion").GetInt32()));
        Assert.False(identity.TryGetProperty("stage3Row", out _));
        Assert.False(hit.TryGetProperty("reviewPriority", out _));
        Assert.Equal(["DIRECT_DOCUMENT_MATCH", "UNIQUE_IDENTIFIER_AGREEMENT"], Strings(identity, "reasonCodes"));
        var quality = revision.GetProperty("quality");
        Assert.Equal((1, 9), (quality.GetProperty("hits").GetInt32(), quality.GetProperty("comparisonCells").GetInt32()));

        var explained = Assert.Single(revision.GetProperty("explanation").GetProperty("hits").EnumerateArray());
        var disposition = explained.GetProperty("disposition");
        Assert.True(disposition.GetProperty("advisory").GetBoolean());
        Assert.Equal("ON_LIST", Str(disposition, "recommendation"));
        Assert.Equal(["ART22_IDENTITY_MATCH"], Strings(disposition, "reasonCodes"));
        var conclusion = Str(explained.GetProperty("summary"), "conclusion");
        Assert.Contains("是同一人（MATCH），名單與受檢對象的證件號碼、類型及發證國相符", conclusion, StringComparison.Ordinal);
        Assert.Contains("系統判定身分，由人員決定處置。", conclusion, StringComparison.Ordinal);
        var view = await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/hits/1?view=summary", ct);
        var evidence = Assert.Single(view.GetProperty("decisiveEvidence").EnumerateArray());
        Assert.Equal(("DOCUMENT", "EXACT", "UNIQUE"), (Str(evidence, "group"), Str(evidence, "status"), Str(evidence, "strength")));

        var workbook = WorkbookTests.Read(await client.GetByteArrayAsync($"/api/cases/{caseId}/workbook", ct));
        var rows = workbook.Single(sheet => sheet.Name == "命中").Rows;
        var exported = Assert.Single(rows.Skip(1));
        Assert.Equal("MATCH", exported[Array.IndexOf(rows[0], "身分判斷")]);
        Assert.Equal("HIT", exported[Array.IndexOf(rows[0], "對外結果")]);
        var reasons = workbook.Single(sheet => sheet.Name == "代碼").Rows;
        Assert.Contains(reasons, row => row[0] == "DIRECT_DOCUMENT_MATCH");
    }

    /// <summary>
    /// What a reviewer reads of each hit, through the API, as the Golden Cases' expected.yaml gives it. A hit is
    /// "condition type|status|basis|legal stage|legal stage basis|identity decision|pair result|review priority|pair reason codes|identity reason codes";
    /// "-" is null (absent from the JSON), lists are comma-separated. Stage bases from watchlist-and-adverse-information.md#stage-from-attached-news,
    /// priorities from pipeline-api-and-batch.md#explanation-contents; a pair not in REVIEW has no review priority.
    /// The news digest (watchlist-and-adverse-information.md#news-digest): an event type the news states (with the requested penalty
    /// after a colon: the term asked), and one it must not hold.
    /// </summary>
    [Theory]
    [InlineData("GC-01", null, null,
        "ADVERSE_MEDIA|HIT|CATEGORY_MAPPING|UNKNOWN|-|NO_MATCH|NO_HIT|-||-",
        "ADVERSE_MEDIA|HIT|CATEGORY_MAPPING|UNKNOWN|-|NO_MATCH|NO_HIT|-||-")]
    [InlineData("GC-02", null, "INDICTMENT", // 分案偵辦 is not reported as indictment
        "ADVERSE_MEDIA|HIT|CATEGORY_MAPPING|ALLEGED|STAGE_UNDER_INVESTIGATION|REVIEW|REVIEW|LOW||NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER")]
    [InlineData("GC-03", null, null,
        "OFFICIAL_WANTED_LIST|HIT|CATEGORY_MAPPING|WANTED|STAGE_OFFICIAL_WANTED_LIST|PROBABLE_MATCH|REVIEW|HIGH||CONSISTENT_AT_AVAILABLE_PRECISION,NO_BILATERAL_DIRECT_IDENTIFIER")]
    [InlineData("GC-11", null, null,
        "ADVERSE_MEDIA|HIT|CATEGORY_MAPPING|UNKNOWN|-|PROBABLE_MATCH|REVIEW|HIGH||CONSISTENT_AT_AVAILABLE_PRECISION,NO_BILATERAL_DIRECT_IDENTIFIER")]
    [InlineData("GC-12", "INDICTMENT:十八年", "CONVICTION", // indictment and the 18-year sentencing request asked of each; 求刑 is not a sentence
        "ADVERSE_MEDIA|HIT|CATEGORY_MAPPING|INDICTED|STAGE_KEYWORD|REVIEW|REVIEW|LOW||NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER")]
    public async Task Case_outputs_carry_conditions_pair_results_and_codes(string gc, string? profileEvent, string? absentEvent, params string[] expectedHits)
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = api.CreateClient();
        using var created = await client.PostAsync("/api/cases", Upload(gc, "evt-outputs-" + gc, "subject-outputs-" + gc), ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var caseId = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("caseId").GetString();
        var revision = await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/revisions/1", ct);
        var hits = revision.GetProperty("result").GetProperty("hits").EnumerateArray().ToList();
        var explained = revision.GetProperty("explanation").GetProperty("hits").EnumerateArray().ToList();
        var newsFiles = GoldenCaseFiles.Read(gc).Keys.Where(n => n.StartsWith("新聞資訊_", StringComparison.Ordinal)).ToList();

        Assert.Equal(expectedHits.Length, hits.Count);
        foreach (var (hit, e, expected) in hits.Zip(explained, expectedHits))
        {
            var f = expected.Split('|');
            var c = Assert.Single(hit.GetProperty("conditions").EnumerateArray());
            Assert.Equal(f[..5], new[] { Str(c, "type"), Str(c, "status"), Str(c, "basis"), Str(c, "legalStage"), Str(c, "legalStageBasis") ?? "-" });
            Assert.Empty(Strings(c, "reasonCodes")); // the rules alone: no condition reason (#three-readers)
            Assert.False(c.TryGetProperty("stageReaders", out _)); // no model configured
            var identity = hit.GetProperty("identity");
            Assert.Equal(f[5..8], new[] { Str(identity, "decision"), Str(hit, "pairResult"), Str(hit, "reviewPriority") ?? "-" });
            Assert.Equal(List(f[8]), Strings(hit, "pairReasonCodes"));
            if (f[9] != "-") Assert.Equal(List(f[9]), Strings(identity, "reasonCodes"));

            // The explanation names the condition, and its stage with the catalog's name of the rule that gave it.
            var external = e.GetProperty("summary").GetProperty("externalData").GetString()!;
            Assert.Contains("判定為 " + f[0], external, StringComparison.Ordinal);
            if (f[4] != "-")
            {
                var rule = await client.GetFromJsonAsync<JsonElement>("/api/codes/" + f[4], ct);
                Assert.Contains($"法律階段 {f[3]}（依據：{rule.GetProperty("name").GetString()}（{f[4]}））", external, StringComparison.Ordinal);
            }

            // Each hit with attached news carries its digest, citing the attached news source; the Profile person comes first.
            var profileId = Str(e, "profileId")!;
            var hasNews = newsFiles.Contains($"新聞資訊_{profileId}.txt");
            Assert.Equal(hasNews, e.GetProperty("attachedNews").GetBoolean());
            Assert.Equal(hasNews, e.TryGetProperty("newsDigest", out var digest));
            if (!hasNews) continue;
            var cited = Assert.Single(e.GetProperty("sources").EnumerateArray(), s => s.GetProperty("attachedToProfile").GetBoolean() && Str(s, "usedFor") == "LEGAL_STAGE");
            Assert.Equal(Str(cited, "ref"), Str(digest, "sourceRef"));
            var summary = Strings(digest, "summary");
            Assert.Contains($"[{Str(digest, "sourceRef")}]", summary[0], StringComparison.Ordinal);
            var first = digest.GetProperty("people")[0];
            Assert.Equal("PROFILE_NAME", Str(first, "match"));
            Assert.Contains(Str(first, "name"), Strings(hit.GetProperty("profile"), "names"));
            var events = digest.GetProperty("events").EnumerateArray().ToList();
            if (profileEvent?.Split(':') is [var type, .. var asked])
                Assert.Contains(events, v => Str(v, "type") == type && Str(v, "certainty") == "STATED" && Str(v, "requestedPenalty") == asked.SingleOrDefault());
            if (absentEvent is not null) Assert.DoesNotContain(events, v => Str(v, "type") == absentEvent);
            Assert.All(events, v => Assert.False(v.TryGetProperty("penalty", out _) && Str(v, "type") != "CONVICTION")); // a penalty only on a conviction
            // An event about nobody named is said so in the summary.
            if (events.Any(v => Str(v, "actor") is null)) Assert.Contains(summary, l => l.Contains("未指明對象", StringComparison.Ordinal));
        }
    }

    /// <summary>The nine fields of the comparison table, in order and wording (pipeline-api-and-batch.md#explanation-contents).</summary>
    private static readonly string[] ComparisonFields =
        ["中文姓名", "英文姓名", "國籍／所在地國家", "年齡（出生日期）", "性別", "證件號碼／統編", "地址", "職業／任職機構", "其他可識別身分資訊"];

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v.GetString() : null;

    private static string[] Strings(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? [.. v.EnumerateArray().Select(x => x.GetString()!)] : [];

    private static string[] List(string commaSeparated) => commaSeparated.Length == 0 ? [] : commaSeparated.Split(',');

    [Fact]
    public async Task A_case_reads_from_summary_to_hit_detail_to_its_revisions()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = api.CreateClient();

        using var created = await client.PostAsync("/api/cases", Upload("GC-03", "evt-views"), ct);
        var summary = await created.Content.ReadFromJsonAsync<JsonElement>(ct);
        var caseId = summary.GetProperty("caseId").GetString();
        Assert.Equal($"/api/cases/{caseId}", created.Headers.Location?.OriginalString);
        Assert.Equal("REVIEW", summary.GetProperty("result").GetString());
        Assert.Equal("案件結果 REVIEW（revision 1）：1 個 hit，1 個需複核", summary.GetProperty("conclusion").GetString()); // pipeline-api-and-batch.md#views

        var line = summary.GetProperty("hits")[0];
        Assert.Equal(("90000031", "DJ:90000031"), (line.GetProperty("profileId").GetString(), line.GetProperty("profileKey").GetString()));
        // The summary's hit link reads the hit summary, without the compared values; the full hit is the default view.
        var hit = await client.GetFromJsonAsync<JsonElement>(line.GetProperty("link").GetString(), ct);
        Assert.Equal(4, hit.GetProperty("stage3Row").GetInt32());
        Assert.Equal("90000031", hit.GetProperty("profileId").GetString());
        Assert.False(hit.TryGetProperty("comparison", out _));
        // identity-adjudication.md#contrastive-explanation, GC-03 on row 4: a full DOB that agrees keeps row 4 and is not listed;
        // one more than two years off is the stage 1 rule, without a row.
        Assert.Equal([("DOCUMENT", "AGREE", (int?)null, "DIRECT_DOCUMENT_MATCH"), ("DOCUMENT", "CONFLICT", 1, "DOCUMENT_IDENTITY_CONFLICT"), ("DATE_OF_BIRTH", "CONFLICT", null, "FULL_DOB_CONFLICT")],
            hit.GetProperty("wouldChangeIf").EnumerateArray().Select(w => (Str(w, "field"), Str(w, "assumption"),
                w.TryGetProperty("stage3Row", out var row) && row.ValueKind == JsonValueKind.Number ? row.GetInt32() : (int?)null, Str(w, "reasonCode"))));
        var detail = await client.GetFromJsonAsync<JsonElement>(hit.GetProperty("detail").GetString(), ct);
        Assert.Equal(ComparisonFields, detail.GetProperty("comparison").EnumerateArray().Select(r => r.GetProperty("field").GetString()));
        Assert.Equal(detail.GetRawText(), (await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/hits/1", ct)).GetRawText());
        using var missing = await client.GetAsync($"/api/cases/{caseId}/hits/99", ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        using var again = await client.PostAsync($"/api/cases/{caseId}/analyses", Files("GC-03"), ct);
        Assert.Equal(2, (await again.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("effectiveRevision").GetInt32());
        var revisions = await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/revisions", ct);
        Assert.Equal(2, revisions.GetArrayLength());
        Assert.True(revisions[1].GetProperty("effective").GetBoolean());
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/hits/1?revision=1&view=summary", ct)).GetProperty("revision").GetInt32());
        Assert.Equal(2, (await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/hits/1?view=summary", ct)).GetProperty("revision").GetInt32());
        var revision = await client.GetFromJsonAsync<JsonElement>((await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}?view=summary", ct)).GetProperty("revision").GetString(), ct);
        Assert.Equal(2, revision.GetProperty("revision").GetInt32());
        // pipeline-api-and-batch.md#lineage-and-quality: every input file, with its SHA-256.
        Assert.Equal(GoldenCaseFiles.Read("GC-03").Keys.Order(StringComparer.Ordinal),
            revision.GetProperty("lineage").GetProperty("inputFiles").EnumerateArray().Select(f => f.GetProperty("name").GetString()!).Order(StringComparer.Ordinal));
        Assert.Equal(1, revision.GetProperty("quality").GetProperty("hits").GetInt32());
        // The Case itself (view=full, the default) carries the full record of its effective revision.
        var full = await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}", ct);
        Assert.Equal((caseId, 2), (full.GetProperty("case").GetProperty("caseId").GetString(), full.GetProperty("effective").GetProperty("revision").GetInt32()));
        Assert.Equal(revision.GetRawText(), full.GetProperty("effective").GetRawText());
        Assert.Equal(full.GetRawText(), (await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}?view=full", ct)).GetRawText());

        // The workbook renders the effective revision, or ?revision=, and is never cached. Each one is counted by view.
        var counted = new System.Collections.Concurrent.ConcurrentBag<(string Instrument, object? View)>();
        using var meters = new System.Diagnostics.Metrics.MeterListener();
        meters.InstrumentPublished = (i, l) => { if (i.Meter.Name == Services.AmlTelemetry.Name && i.Name.StartsWith("aml.workbook", StringComparison.Ordinal)) l.EnableMeasurementEvents(i); };
        void Seen<T>(System.Diagnostics.Metrics.Instrument i, T _, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? __)
        {
            foreach (var t in tags) if (t.Key == "view") counted.Add((i.Name, t.Value));
        }
        meters.SetMeasurementEventCallback<long>(Seen);
        meters.SetMeasurementEventCallback<double>(Seen);
        meters.Start();
        using var workbook = await client.GetAsync($"/api/cases/{caseId}/workbook?revision=1", ct);
        Assert.Equal(HttpStatusCode.OK, workbook.StatusCode);
        Assert.Equal(Infra.Excel.Xlsx.ContentType, workbook.Content.Headers.ContentType?.MediaType);
        Assert.Equal(("attachment", $"case-{caseId}-revision-1.xlsx"), (workbook.Content.Headers.ContentDisposition?.DispositionType, workbook.Content.Headers.ContentDisposition?.FileName));
        Assert.NotNull(workbook.Content.Headers.ContentLength);
        Assert.Empty(workbook.Content.Headers.ContentEncoding);
        Assert.Equal((null, null), (workbook.Headers.ETag, workbook.Content.Headers.LastModified));
        Assert.Empty(workbook.Headers.AcceptRanges);
        Assert.True(workbook.Headers.CacheControl?.NoStore);
        Assert.Equal(["nosniff"], workbook.Headers.GetValues("X-Content-Type-Options"));
        var sheets = GoldenCases.WorkbookTests.Read(await workbook.Content.ReadAsByteArrayAsync(ct));
        Assert.Equal(["說明", "命中", "比對", "證據", "證據分數", "來源", "新聞人物", "新聞事件", "模型人物", "模型事件", "變更", "代碼"], sheets.Select(s => s.Name)); // pipeline-api-and-batch.md#case-workbook
        var fullBook = GoldenCases.WorkbookTests.Read(await client.GetByteArrayAsync($"/api/cases/{caseId}/workbook?view=full", ct));
        Assert.Contains("受檢對象的值", fullBook.Single(s => s.Name == "比對").Rows[0]);
        Assert.DoesNotContain("受檢對象的值", sheets.Single(s => s.Name == "比對").Rows[0]);
        // Revision 1 is no longer effective, so its conclusion only points to the effective one.
        Assert.Contains(sheets[0].Rows, row => row[1] == "結論" && row[2]!.Contains("生效 revision 為 2", StringComparison.Ordinal));
        using var noRevision = await client.GetAsync($"/api/cases/{caseId}/workbook?revision=9", ct);
        Assert.Equal(HttpStatusCode.NotFound, noRevision.StatusCode);
        // One measurement per workbook issued and none for the 404. Only the endpoint records them, and tests of one class run in turn.
        foreach (var instrument in new[] { "aml.workbooks", "aml.workbook.duration", "aml.workbook.size" })
            Assert.Equal(["full", "summary"], counted.Where(m => m.Instrument == instrument).Select(m => m.View as string).Order());

        var found = await client.GetFromJsonAsync<JsonElement>("/api/cases?subjectRef=subject-GC-03", ct);
        Assert.Contains(found.GetProperty("items").EnumerateArray(), i => i.GetProperty("caseId").GetString() == caseId);
    }

    [Fact]
    public async Task A_case_is_created_from_json_with_201_and_a_repeat_returns_200()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = api.CreateClient();
        var files = GoldenCaseFiles.Read("GC-11");
        var body = new { subjectRef = "subject-json", triggerEventId = "evt-json", files };

        using var created = await client.PostAsJsonAsync("/api/cases", body, ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var caseId = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("caseId").GetString();
        Assert.Equal($"/api/cases/{caseId}", created.Headers.Location?.OriginalString);
        // JSON files are text: their source hash is the SHA-256 of the UTF-8 encoding.
        var lineage = (await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/revisions/1", ct)).GetProperty("lineage");
        var caseFile = lineage.GetProperty("inputFiles").EnumerateArray().Single(f => f.GetProperty("name").GetString()!.StartsWith("案件資訊", StringComparison.Ordinal));
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(files[caseFile.GetProperty("name").GetString()!]))),
            caseFile.GetProperty("sha256").GetString());

        using var repeated = await client.PostAsJsonAsync("/api/cases", body, ct);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(caseId, (await repeated.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("caseId").GetString());

        var openApi = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json", ct);
        var content = openApi.GetProperty("paths").GetProperty("/api/cases").GetProperty("post").GetProperty("requestBody").GetProperty("content");
        Assert.True(content.TryGetProperty("multipart/form-data", out _));
        Assert.True(content.TryGetProperty("application/json", out _));
    }

    [Fact]
    public async Task Workbooks_past_the_concurrency_limit_are_refused_with_429_and_other_endpoints_are_not()
    {
        var ct = TestContext.Current.CancellationToken;
        // One permit and no queue; the Case store holds the first request until the test opens it.
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var limited = api.WithWebHostBuilder(b => b
            .UseSetting("Api:WorkbookConcurrency", "1").UseSetting("Api:WorkbookQueue", "0")
            .ConfigureTestServices(s => s.AddSingleton<Core.Ports.ICaseStore>(sp =>
            {
                var proxy = System.Reflection.DispatchProxy.Create<Core.Ports.ICaseStore, Gated>();
                var gate = (Gated)(object)proxy;
                (gate.Inner, gate.Entered, gate.Open) = (ActivatorUtilities.CreateInstance<Infra.Persistence.Repositories.CaseStore>(sp), entered, open);
                return proxy;
            })));
        using var client = limited.CreateClient();

        var held = client.GetAsync("/api/cases/unknown/workbook", ct);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
            using var refused = await client.GetAsync("/api/cases/unknown/workbook", ct);
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
            Assert.Equal(["1"], refused.Headers.GetValues("Retry-After"));
            var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal(("/api/codes/HTTP_ERROR", 429), (problem.GetProperty("type").GetString(), problem.GetProperty("status").GetInt32()));
            Assert.Contains("Retry-After", problem.GetProperty("fix").GetString(), StringComparison.Ordinal);
            using var other = await client.GetAsync("/api/codes/HTTP_ERROR", ct);
            Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        }
        finally
        {
            open.TrySetResult(); // a failed assertion must not leave the held request hanging the host's disposal
        }
        using var first = await held;
        Assert.Equal(HttpStatusCode.NotFound, first.StatusCode);
        using var again = await client.GetAsync("/api/cases/unknown/workbook", ct);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    /// <summary>Settings that cannot work stop the start; the message names the setting. A language model's timeout must stay
    /// below the batch deadline, and so must the budget of all its calls in one analysis, else slow answers time the job out
    /// instead of dropping the reader (docs/decisions.md#sources-and-list-types).</summary>
    [Theory]
    [InlineData("Api:WorkbookConcurrency", "Api:WorkbookConcurrency=0", "Api:WorkbookQueue=64")]
    [InlineData("Api:WorkbookConcurrency", "Api:WorkbookConcurrency=16", "Api:WorkbookQueue=-1")]
    [InlineData("StageModels:LlmTimeoutSeconds", "StageModels:LlmUrl=http://127.0.0.1:9/", "StageModels:LlmModel=m", "StageModels:LlmTimeoutSeconds=120")]
    [InlineData("StageModels:LlmTimeoutSeconds", "StageModels:LlmUrl=http://127.0.0.1:9/", "StageModels:LlmModel=m", "StageModels:LlmTimeoutSeconds=0")]
    [InlineData("StageModels:LlmTimeoutSeconds", "StageModels:LlmUrl=http://127.0.0.1:9/", "StageModels:LlmModel=m", "Batch:Timeout=00:00:30")]
    // The budget of one analysis's language-model calls: at least one call's timeout, below the batch deadline.
    [InlineData("StageModels:LlmBudgetSeconds", "StageModels:LlmUrl=http://127.0.0.1:9/", "StageModels:LlmModel=m", "StageModels:LlmBudgetSeconds=0")]
    [InlineData("StageModels:LlmBudgetSeconds", "StageModels:LlmUrl=http://127.0.0.1:9/", "StageModels:LlmModel=m", "StageModels:LlmBudgetSeconds=30")]
    [InlineData("StageModels:LlmBudgetSeconds", "StageModels:LlmUrl=http://127.0.0.1:9/", "StageModels:LlmModel=m", "StageModels:LlmBudgetSeconds=120")]
    // The common-name guard's two numbers, in their ranges, for a country that has name statistics, and nothing else under NameFrequency.
    [InlineData("NameFrequency:TW:DependenceFactor must be a number in 1..1000", "NameFrequency:TW:DependenceFactor=0")]
    [InlineData("NameFrequency:TW:DependenceFactor", "NameFrequency:TW:DependenceFactor=abc")]
    [InlineData("NameFrequency:TW:DependenceFactor", "NameFrequency:TW:DependenceFactor=1e308")]
    [InlineData("NameFrequency:TW:MaxNamesakes must be a whole number in 1..1000000", "NameFrequency:TW:MaxNamesakes=-100")]
    [InlineData("NameFrequency:TW:MaxNamesakes", "NameFrequency:TW:MaxNamesakes=40.5")]
    [InlineData("NameFrequency:TW:MaxNamesakes", "NameFrequency:TW:MaxNamesakes=1000001")]
    [InlineData("NameFrequency:tw:MaxNamesakes", "NameFrequency:tw:MaxNamesakes=0")]
    [InlineData("NameFrequency:JP", "NameFrequency:JP:MaxNamesakes=100")]
    [InlineData("NameFrequency:TW:MaxNamesake is not a setting", "NameFrequency:TW:MaxNamesake=40")]
    [InlineData("NameFrequency:TW must hold", "NameFrequency:TW=40")]
    [InlineData("NameFrequency must hold", "NameFrequency=40")]
    // A number is one value: an array (…:0), an object (…:Limit) or an environment sub-key (NameFrequency__TW__…__value) is refused.
    [InlineData("NameFrequency:TW:DependenceFactor must be one number", "NameFrequency:TW:DependenceFactor:0=10")]
    [InlineData("NameFrequency:TW:DependenceFactor must be one number", "NameFrequency:TW:DependenceFactor:Factor=10")]
    [InlineData("NameFrequency:TW:DependenceFactor must be one number", "NameFrequency:TW:DependenceFactor:value=10")]
    [InlineData("NameFrequency:TW:MaxNamesakes must be one number", "NameFrequency:TW:MaxNamesakes:0=40")]
    [InlineData("NameFrequency:TW:MaxNamesakes must be one number", "NameFrequency:TW:MaxNamesakes:Limit=40")]
    [InlineData("NameFrequency:TW:MaxNamesakes must be one number", "NameFrequency:TW:MaxNamesakes:value=40")]
    // Both numbers read alike: no sign, no spaces.
    [InlineData("NameFrequency:TW:DependenceFactor", "NameFrequency:TW:DependenceFactor=+5")]
    [InlineData("NameFrequency:TW:DependenceFactor", "NameFrequency:TW:DependenceFactor= 5 ")]
    [InlineData("NameFrequency:TW:MaxNamesakes", "NameFrequency:TW:MaxNamesakes=+40")]
    // The match weight's parameter file must be readable.
    [InlineData("Identity:FellegiSunterParameters: the file 'no-such-fs-parameters.json' cannot be read", "Identity:FellegiSunterParameters=no-such-fs-parameters.json")]
    public void A_setting_that_cannot_work_stops_the_start(string named, params string[] settings)
    {
        using var broken = api.WithWebHostBuilder(b =>
        {
            foreach (var s in settings) b.UseSetting(s[..s.IndexOf('=')], s[(s.IndexOf('=') + 1)..]);
        });
        Assert.Contains(named, Assert.Throws<InvalidOperationException>(() => broken.CreateClient()).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The configured limit reaches the decision and the lineage through the API (identity-adjudication.md#direct-name-and-birth-match).
    /// Invented person: 阮彥澄, male, born 1980-05-20, Taiwanese on both sides, 43.2 estimated namesakes. Under the limit 40
    /// the name is common for the direct rule, and the match weight (25.39) does not conclude a pair the rule refused.
    /// </summary>
    [Theory]
    [InlineData(null, null, "MATCH", "估計同名同姓 43.2 人，上限 100", 5.0, 100)]
    [InlineData(null, "40", "PROBABLE_MATCH", "估計同名同姓 43.2 人，上限 40", 5.0, 40)]
    // A factor of 2 instead of 5: 2 × 49,289 × 4,094 / 23,373,283 = 17.3.
    [InlineData("2", null, "MATCH", "估計同名同姓 17.3 人，上限 100", 2.0, 100)]
    public async Task The_configured_common_name_limit_decides_and_is_in_the_lineage(string? factor, string? limit, string decision, string numbers, double storedFactor, int stored)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = api.WithWebHostBuilder(b =>
        {
            if (factor is not null) b.UseSetting("NameFrequency:TW:DependenceFactor", factor);
            if (limit is not null) b.UseSetting("NameFrequency:tw:MaxNamesakes", limit);
        });
        using var client = host.CreateClient();
        var form = new MultipartFormDataContent();
        foreach (var (name, text) in NameBirthCase())
            form.Add(new StringContent(text), "files", name);
        form.Add(new StringContent("subject-name-birth"), "subjectRef");
        form.Add(new StringContent($"evt-name-birth-{factor}-{limit}"), "triggerEventId");

        using var created = await client.PostAsync("/api/cases", form, ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var caseId = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("caseId").GetString();
        var revision = await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/revisions/1", ct);
        var identity = revision.GetProperty("result").GetProperty("hits")[0].GetProperty("identity");
        Assert.Equal(decision, identity.GetProperty("decision").GetString());
        Assert.Equal(limit is null ? "DIRECT_NAME_BIRTH_MATCH" : "CONSISTENT_AT_AVAILABLE_PRECISION", identity.GetProperty("reasonCodes")[0].GetString());
        Assert.EndsWith(numbers, identity.GetProperty("evidence").GetProperty("NAME").GetProperty("note").GetString(), StringComparison.Ordinal);
        var used = Assert.Single(revision.GetProperty("lineage").GetProperty("nameFrequency").EnumerateArray());
        Assert.Equal(("TW", storedFactor, stored), (used.GetProperty("country").GetString(), used.GetProperty("dependenceFactor").GetDouble(), used.GetProperty("maxNamesakes").GetInt32()));
    }

    /// <summary>
    /// The match weight's parameter file (identity-adjudication.md#calibration-weight): a valid set replaces the default and
    /// is named on the pair's weight and in the stored lineage; a file without levels keeps the default (trained) table; an
    /// invalid one stops the start with what is wrong. Without a file the default fs-synthetic-2-t1 is in force; neither it
    /// nor any version the product embedded before it may name a supplied set.
    /// </summary>
    [Theory]
    [InlineData("""{"version":"fs-shadow-0.1"}""", "the version 'fs-shadow-0.1' was an earlier embedded default's; a supplied set needs a version of its own.", null, 0)]
    [InlineData("""{"version":"fs-calibration-0.1"}""", "the version 'fs-calibration-0.1' was an earlier embedded default's; a supplied set needs a version of its own.", null, 0)]
    [InlineData("""{"version":"fs-calibration-0.2"}""", "the version 'fs-calibration-0.2' was an earlier embedded default's; a supplied set needs a version of its own.", null, 0)]
    [InlineData("""{"version":"fs-placeholder-0.3"}""", "the version 'fs-placeholder-0.3' was an earlier embedded default's; a supplied set needs a version of its own.", null, 0)]
    [InlineData("""{"version":"fs-api-test","levels":{"NAME:EXACT":{"m":0.8,"u":0.0125}}}""", null, "fs-api-test", 0.8)]
    [InlineData("""{"version":"fs-api-partial","noMatchAtOrBelow":-30}""", null, "fs-api-partial", 0.7840165721761884)]
    [InlineData(null, null, "fs-synthetic-2-t1", 0.7840165721761884)]
    [InlineData("""{"levels":{}}""", "The Fellegi-Sunter parameter set has no version.", null, 0)]
    [InlineData("""{"version":"fs-synthetic-2-t1","matchAtOrAbove":12}""", "the version 'fs-synthetic-2-t1' is the embedded default's; a supplied set needs a version of its own.", null, 0)]
    [InlineData("""{"version":"fs-synthetic-2","matchAtOrAbove":12}""", "the version 'fs-synthetic-2' was an earlier embedded default's; a supplied set needs a version of its own.", null, 0)]
    [InlineData("""{"version":"v","levels":null}""", "The Fellegi-Sunter parameter set has no levels: 'levels' is null; give an object of GROUP:LEVEL to { m, u }.", null, 0)]
    public async Task The_configured_match_weight_parameters_reach_the_weight_and_the_lineage(string? json, string? error, string? version, double nameM)
    {
        var ct = TestContext.Current.CancellationToken;
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, json ?? "", ct);
            await using var host = api.WithWebHostBuilder(b =>
            {
                if (json is not null) b.UseSetting("Identity:FellegiSunterParameters", path);
            });
            if (error is not null)
            {
                var message = Assert.Throws<InvalidOperationException>(() => host.CreateClient()).Message;
                Assert.Equal($"Identity:FellegiSunterParameters ('{path}'): {error}", message);
                return;
            }
            using var client = host.CreateClient();
            var form = new MultipartFormDataContent();
            foreach (var (name, text) in NameBirthCase())
                form.Add(new StringContent(text), "files", name);
            form.Add(new StringContent("subject-match-weight"), "subjectRef");
            form.Add(new StringContent($"evt-match-weight-{version}"), "triggerEventId");
            using var created = await client.PostAsync("/api/cases", form, ct);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var caseId = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("caseId").GetString();
            var revision = await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/revisions/1", ct);
            var weight = revision.GetProperty("result").GetProperty("hits")[0].GetProperty("identity").GetProperty("matchWeight");
            Assert.Equal((version, version),
                (weight.GetProperty("parameterVersion").GetString(), revision.GetProperty("lineage").GetProperty("matchWeightParameters").GetString()));
            // 阮彥澄, TW on both sides: NAME:EXACT's u is the name's share of the population (43.2 of 23,373,283); m is the set's.
            var term = weight.GetProperty("terms").EnumerateArray().Single(t => t.GetProperty("level").GetString() == "NAME:EXACT");
            Assert.Equal(("NAME_STATISTICS:TW", 43.2 / 23_373_283, nameM),
                (term.GetProperty("uSource").GetString(), term.GetProperty("u").GetDouble(), term.GetProperty("m").GetDouble()));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// The start-up log names the set in force and whether each threshold is set. A file that leaves the thresholds out
    /// inherits the default's (MATCH at 23.61, no lower threshold), so a file written before thresholds existed now
    /// concludes MATCH; null turns a side off, a value sets it.
    /// </summary>
    [Theory]
    [InlineData(null, "Match weight parameter set fs-synthetic-2-t1: MATCH at or above 23.61, NO_MATCH at or below not set")]
    [InlineData("""{"version":"bank-old"}""", "Match weight parameter set bank-old: MATCH at or above 23.61, NO_MATCH at or below not set")]
    [InlineData("""{"version":"bank-low","noMatchAtOrBelow":-7.07}""", "Match weight parameter set bank-low: MATCH at or above 23.61, NO_MATCH at or below -7.07")]
    [InlineData("""{"version":"bank-off","matchAtOrAbove":null,"noMatchAtOrBelow":null}""", "Match weight parameter set bank-off: MATCH at or above not set, NO_MATCH at or below not set")]
    public void The_start_logs_the_parameter_set_in_force(string? json, string line)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json ?? "");
            var log = new StartLog();
            using var host = api.WithWebHostBuilder(b =>
            {
                if (json is not null) b.UseSetting("Identity:FellegiSunterParameters", path);
                b.UseSetting("Logging:LogLevel:Default", "Information");
                b.ConfigureTestServices(s => s.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(log));
            });
            using var client = host.CreateClient();
            Assert.Equal([(Microsoft.Extensions.Logging.LogLevel.Information, line)], log.Entries.Where(e => e.Message.StartsWith("Match weight parameter set", StringComparison.Ordinal)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class StartLog : Microsoft.Extensions.Logging.ILoggerProvider, Microsoft.Extensions.Logging.ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<(Microsoft.Extensions.Logging.LogLevel Level, string Message)> Entries { get; } = new();
        public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Entries.Enqueue((logLevel, formatter(state, exception)));
        public void Dispose() { }
    }

    private static Dictionary<string, string> NameBirthCase() => new()
    {
        ["客戶-背景資料.txt"] = string.Join('\n',
            "基本資料", "客戶號碼", "C1234567", "客戶別名", "-", "性別", "男", "客戶名稱", "Juan Yen-Cheng", "出生日期", "1980/5/20",
            "證件種類", "身分證統一編號", "國籍 1", "Taiwan", "發照地", "-", "本地名稱", "阮彥澄", "出生地點", "-", "證件號碼", "A123456789", "國籍 2", "-",
            "詳細資料", "客戶類型", "個人", "職業", "服務業(7)", "職稱", "", "稅號/統一編號", "-", "年收入", "0") + "\n",
        ["案件資訊.txt"] = "編號\t被偵測到的名字\t資料類別\t關聯方參考號碼\t資料來源\t是否符合名單？\n"
            + "1\t阮彥澄\t客戶\t-\t客戶名稱\t-\n\n疑似符合的名單資料\n"
            + "編號\t姓名/名稱\t相似度分數\tSDN禁制類別\t名單資料編號\t是否符合名單？\t理由\tIs RCA?\tName Property\n"
            + "全不符合\t全符合\tPEP\t黑名單\t負面新聞\n"
            + "1\t阮彥澄\t100\tDJ PRIMARY\t90000071\t-\t-\t-\t不是\t\t\t\n",
        ["名單資料_90000071.txt"] = string.Join('\n',
            "Profile_ID:\t90000071", "記錄類型:\tPerson", "性別:\tMale", "已故?:\tFalse", "狀態:\tActive",
            "主要名稱:", "編號\t名字\t姓", "1\tYen-Cheng\tJuan", "OSN\t阮彥澄",
            "國家資料:", "編號\t類型\t國家", "1\tCitizenship\tTaiwan",
            "日期:", "編號\t類型\t日期", "1\tDate of Birth\t1980/5/20",
            "類別:", "編號\t描述1\t描述2", "1\tSpecial Interest Person (SIP)\tFraud") + "\n",
    };

    /// <summary>A Case store whose GetAsync says it was entered, then waits until <see cref="Open"/> is set.</summary>
    public class Gated : System.Reflection.DispatchProxy
    {
        internal Core.Ports.ICaseStore Inner { get; set; } = null!;
        internal TaskCompletionSource Entered { get; set; } = null!;
        internal TaskCompletionSource Open { get; set; } = null!;

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.Name == nameof(Core.Ports.ICaseStore.GetAsync) ? HeldAsync(targetMethod, args) : targetMethod.Invoke(Inner, args);

        private async Task<Core.CaseState.CaseRecord?> HeldAsync(System.Reflection.MethodInfo targetMethod, object?[]? args)
        {
            Entered.TrySetResult();
            await Open.Task;
            return await (Task<Core.CaseState.CaseRecord?>)targetMethod.Invoke(Inner, args)!;
        }
    }

    private static StringContent Charset(StringContent content, string charset)
    {
        content.Headers.ContentType!.CharSet = charset;
        return content;
    }

    private static MultipartFormDataContent Files(string gc, Func<string, string, string>? edit = null)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, text) in GoldenCaseFiles.Read(gc))
            form.Add(new StringContent(edit?.Invoke(name, text) ?? text), "files", name);
        return form;
    }

    /// <summary>GC-08 capability: a source update creates a new revision whose changes are listed; an unchanged re-run lists none.</summary>
    [Fact]
    public async Task Reanalysis_lists_changes_from_the_previous_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = api.CreateClient();
        using var created = await client.PostAsync("/api/cases", Upload("GC-11", "evt-reanalysis"), ct);
        var caseId = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("caseId").GetString();
        var first = await client.GetStringAsync($"/api/cases/{caseId}/revisions/1", ct);

        // Unchanged inputs: revision 2, no changes.
        using var same = await client.PostAsync($"/api/cases/{caseId}/analyses", Files("GC-11"), ct);
        Assert.Equal(2, (await same.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("currentRevision").GetInt32());
        var stable = await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/revisions/2", ct);
        Assert.Equal(0, stable.GetProperty("explanation").GetProperty("changesFromPreviousRevision").GetArrayLength());

        // Source update: the Profile's birth years become 1960 only → more than two years off the customer's, the validated
        // DOB conflict: identity PROBABLE_MATCH → NO_MATCH, pair REVIEW → NO_HIT.
        using var updated = await client.PostAsync($"/api/cases/{caseId}/analyses", Files("GC-11", (name, text) =>
            name.StartsWith("名單資料", StringComparison.Ordinal)
                ? text.Replace("1	Date of Birth	1973", "1	Date of Birth	1960", StringComparison.Ordinal)
                      .Replace("2	Date of Birth	1972", "2	Date of Birth	1960", StringComparison.Ordinal)
                : text), ct);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var changed = await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/revisions/3", ct);
        var changes = changed.GetProperty("explanation").GetProperty("changesFromPreviousRevision").EnumerateArray().ToList();
        Assert.Contains(changes, c => c.GetProperty("kind").GetString() == "IDENTITY_CHANGED"
            && c.GetProperty("from").GetString() == "PROBABLE_MATCH" && c.GetProperty("to").GetString() == "NO_MATCH");
        Assert.Contains(changes, c => c.GetProperty("kind").GetString() == "RESULT_CHANGED"
            && c.GetProperty("from").GetString() == "REVIEW" && c.GetProperty("to").GetString() == "NO_HIT");

        // Revisions are append-only: revision 1 reads byte for byte as before, and revision 2 is kept unchanged as history.
        Assert.Equal(first, await client.GetStringAsync($"/api/cases/{caseId}/revisions/1", ct));
        var rev2 = await client.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/revisions/2", ct);
        Assert.Equal("PROBABLE_MATCH", rev2.GetProperty("result").GetProperty("hits")[0].GetProperty("identity").GetProperty("decision").GetString());
    }

    [Fact]
    public async Task Rejects_non_txt_and_incomplete_uploads()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = api.CreateClient();

        using var exe = new MultipartFormDataContent
        {
            { new StringContent("s"), "subjectRef" }, { new StringContent("t"), "triggerEventId" },
            { new ByteArrayContent([1, 2, 3]), "files", "evil.exe" },
        };
        using var refused = await client.PostAsync("/api/cases", exe, ct);
        var problem = await Problem(refused, HttpStatusCode.BadRequest, "UNSUPPORTED_FILE", ct);
        Assert.Equal("evil.exe", problem.GetProperty("errors")[0].GetProperty("file").GetString());
        using var codes = await client.GetAsync("/api/codes", ct);
        Assert.Equal((HttpStatusCode.OK, true), (codes.StatusCode, codes.Headers.CacheControl?.NoStore));
        using var health = await client.GetAsync("/health", ct);
        Assert.False(health.Headers.Contains("X-Content-Type-Options")); // only /api
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("fix").GetString()));

        using var incomplete = new MultipartFormDataContent
        {
            { new StringContent("s"), "subjectRef" }, { new StringContent("t"), "triggerEventId" },
            { new StringContent("x"), "files", "notes.txt" },
        };
        using var unreadable = await client.PostAsync("/api/cases", incomplete, ct);
        var missing = await Problem(unreadable, HttpStatusCode.BadRequest, "INPUT_INCOMPLETE", ct);
        Assert.Equal(("案件資訊.txt", "MISSING"), (missing.GetProperty("errors")[0].GetProperty("file").GetString(), missing.GetProperty("errors")[0].GetProperty("problem").GetString()));

        using var twice = new MultipartFormDataContent
        {
            { new StringContent("s"), "subjectRef" }, { new StringContent("t"), "triggerEventId" },
            { new StringContent("x"), "files", "案件資訊.txt" }, { new StringContent("x"), "files", "案件資訊_2.txt" },
        };
        using var duplicated = await client.PostAsync("/api/cases", twice, ct);
        var duplicate = await Problem(duplicated, HttpStatusCode.BadRequest, "INPUT_INCOMPLETE", ct);
        Assert.Equal("DUPLICATE", duplicate.GetProperty("errors")[0].GetProperty("problem").GetString());

        // Two files reading as one name, by folder or by letter case: refused, not one of them dropped.
        foreach (var (first, second) in new[] { ("a/名單資料_1.txt", "b/名單資料_1.txt"), (@"C:\a\名單資料_1.txt", "名單資料_1.txt"), ("Notes.txt", "notes.TXT") })
        {
            using var same = new MultipartFormDataContent
            {
                { new StringContent("s"), "subjectRef" }, { new StringContent("t"), "triggerEventId" },
                { new StringContent("x"), "files", first }, { new StringContent("y"), "files", second },
            };
            using var collided = await client.PostAsync("/api/cases", same, ct);
            await Problem(collided, HttpStatusCode.BadRequest, "UNSUPPORTED_FILE", ct);
        }

        // A client's folder is never echoed back.
        using var pathed = new MultipartFormDataContent
        {
            { new StringContent("s"), "subjectRef" }, { new StringContent("t"), "triggerEventId" },
            { new ByteArrayContent([1]), "files", @"C:\Users\someone\Desktop\x.exe" },
        };
        using var pathRefused = await client.PostAsync("/api/cases", pathed, ct);
        Assert.Equal("x.exe", (await Problem(pathRefused, HttpStatusCode.BadRequest, "UNSUPPORTED_FILE", ct)).GetProperty("errors")[0].GetProperty("file").GetString());

        // JSON follows the same rules: a folder in a name or a name repeated in another letter case is UNSUPPORTED_FILE.
        foreach (var files in new[] { new Dictionary<string, string> { ["d/a.txt"] = "x" }, new() { ["A.txt"] = "x", ["a.TXT"] = "y" } })
        {
            using var json = await client.PostAsJsonAsync("/api/cases", new { subjectRef = "s", triggerEventId = "t", files }, ct);
            await Problem(json, HttpStatusCode.BadRequest, "UNSUPPORTED_FILE", ct);
        }

        // A ref is an identifier, not free text; a batch item is checked by the same rules.
        using var longRef = await client.PostAsJsonAsync("/api/cases", new { subjectRef = new string('s', 129), triggerEventId = "t", files = new Dictionary<string, string> { ["a.txt"] = "x" } }, ct);
        Assert.Equal("subjectRef", (await Problem(longRef, HttpStatusCode.BadRequest, "INVALID_REQUEST", ct)).GetProperty("errors")[0].GetProperty("parameter").GetString());
        using var malformedWithLongRef = await client.PostAsJsonAsync("/api/cases", new
        {
            subjectRef = new string('s', 129),
            triggerEventId = "t",
            files = new Dictionary<string, string> { ["a.exe"] = "x" },
        }, ct);
        var mixedErrors = (await Problem(malformedWithLongRef, HttpStatusCode.BadRequest, "INVALID_REQUEST", ct)).GetProperty("errors");
        Assert.Equal(("subjectRef", "a.exe", "TYPE"),
            (mixedErrors[0].GetProperty("parameter").GetString(), mixedErrors[1].GetProperty("file").GetString(), mixedErrors[1].GetProperty("problem").GetString()));
        using var batch = await client.PostAsJsonAsync("/api/batches", new[] { new { subjectRef = "s", triggerEventId = "t", files = new Dictionary<string, string> { ["A.txt"] = "x", ["a.txt"] = "y" } } }, ct);
        Assert.Equal(0, (await Problem(batch, HttpStatusCode.BadRequest, "INVALID_REQUEST", ct)).GetProperty("errors")[0].GetProperty("item").GetInt32());
    }

    /// <summary>An RFC 9457 problem: the status, application/problem+json and the type of its catalog entry.</summary>
    private static async Task<JsonElement> Problem(HttpResponseMessage response, HttpStatusCode status, string code, CancellationToken ct)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore); // every API answer, errors too
        Assert.Equal(["nosniff"], response.Headers.GetValues("X-Content-Type-Options"));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(($"/api/codes/{code}", (int)status), (problem.GetProperty("type").GetString(), problem.GetProperty("status").GetInt32()));
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("detail").GetString()));
        Assert.Equal(JsonValueKind.Array, problem.GetProperty("errors").ValueKind);
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("fix").GetString()));
        return problem;
    }

    [Theory]
    [InlineData("GET", "/api/cases/unknown", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("GET", "/api/cases/unknown/analyses/1", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("GET", "/api/cases/unknown/explanation", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("GET", "/api/lists/merges", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("GET", "/api/cases/unknown/candidates", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("GET", "/api/cases/unknown/candidates?source=other", "none", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("GET", "/api/profiles/unknown", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("GET", "/api/profiles/unknown?view=detail", "none", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("GET", "/api/profiles/search?name=x&top=0", "none", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("GET", "/api/batches/unknown?view=table", "none", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("GET", "/api/batches/unknown?pageSize=0", "none", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("GET", "/api/batches/unknown?status=DONE", "none", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("GET", "/api/batches/unknown?status=1", "none", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("POST", "/api/cases", "json-no-ids", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("POST", "/api/cases", "json-no-files", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("POST", "/api/cases", "json-broken", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("POST", "/api/cases", "form-no-ids", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("POST", "/api/cases", "form-broken", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("POST", "/api/cases", "form-twice", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("POST", "/api/cases", "json-charset", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("POST", "/api/cases", """{"subjectRef":"s","triggerEventId":"t","files":{"x/案件資訊.txt":"x"}}""", HttpStatusCode.BadRequest, "UNSUPPORTED_FILE")]
    [InlineData("POST", "/api/cases/unknown/analyses", "case-files", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("GET", "/api/batches/unknown", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("POST", "/api/batches/unknown/rerun", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("GET", "/api/profiles/unknown/versions", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("POST", "/api/cases", "no-files", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("POST", "/api/cases", "oversize", HttpStatusCode.BadRequest, "UNSUPPORTED_FILE")]
    [InlineData("POST", "/api/cases", """{"subjectRef":"s","triggerEventId":"t","files":{"notes.txt":"x"}}""", HttpStatusCode.BadRequest, "INPUT_INCOMPLETE")]
    [InlineData("POST", "/api/batches", "[]", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("POST", "/api/batches", """[{"subjectRef":"s","triggerEventId":"t","files":{}}]""", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("POST", "/api/batches", """[{"subjectRef":"s","triggerEventId":"t","files":{"a.exe":"x"}}]""", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("POST", "/api/batches", "batch-oversize", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("POST", "/api/batches", "batch-null-file", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("POST", "/api/batches", "batch-null-item", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("POST", "/api/batches", "batch-no-ids", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("POST", "/api/batches", """[{"subjectRef":" ","triggerEventId":"t","files":{"a.txt":"x"}}]""", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("GET", "/api/profiles/search", "none", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("GET", "/api/no-such-route", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("GET", "/api/codes/NO_SUCH_CODE", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("GET", "/api/schemas/no-such-schema", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("GET", "/api/cases/unknown/hits/1", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("GET", "/api/cases/unknown/hits/1?view=table", "none", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("GET", "/api/cases/unknown?view=summary", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("GET", "/api/cases/unknown?view=table", "none", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("GET", "/api/cases/unknown/revisions", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("GET", "/api/cases/unknown/revisions/1", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("GET", "/api/cases/unknown/workbook", "none", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("GET", "/api/cases/unknown/workbook?view=table", "none", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("GET", "/api/cases", "none", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("GET", "/api/cases?subjectRef=s&pageSize=101", "none", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    [InlineData("GET", "/api/cases?subjectRef=s&pageSize=abc", "none", HttpStatusCode.BadRequest, "INVALID_REQUEST")] // binding failure
    [InlineData("DELETE", "/api/cases", "none", HttpStatusCode.MethodNotAllowed, "HTTP_ERROR")]
    [InlineData("GET", "/api/cases?subjectRef=s&pageToken=bm90LWEtdG9rZW4", "none", HttpStatusCode.BadRequest, "INVALID_REQUEST")]
    public async Task Unknown_ids_and_invalid_requests_are_refused(string method, string path, string body, HttpStatusCode expected, string code)
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = api.CreateClient();
        using HttpContent? content = body switch
        {
            "none" => null,
            "case-files" => Files("GC-11"),
            "no-files" => new MultipartFormDataContent { { new StringContent("s"), "subjectRef" }, { new StringContent("t"), "triggerEventId" } },
            "oversize" => new MultipartFormDataContent
            {
                { new StringContent("s"), "subjectRef" }, { new StringContent("t"), "triggerEventId" },
                { new ByteArrayContent(new byte[5 * 1024 * 1024 + 1]), "files", "案件資訊.txt" },
            },
            // Under 5 MB in characters, over 5 MB in UTF-8 bytes: the limit counts bytes.
            "batch-oversize" => JsonContent.Create(new[]
            {
                new { subjectRef = "s", triggerEventId = "t", files = new Dictionary<string, string> { ["a.txt"] = new('名', 2_000_000) } },
            }),
            "batch-null-file" => new StringContent("""[{"subjectRef":"s","triggerEventId":"t","files":{"a.txt":null}}]""", System.Text.Encoding.UTF8, "application/json"),
            "batch-null-item" => new StringContent("[null]", System.Text.Encoding.UTF8, "application/json"),
            "batch-no-ids" => new StringContent("""[{"files":{"a.txt":"x"}}]""", System.Text.Encoding.UTF8, "application/json"),
            "json-no-ids" => new StringContent("""{"files":{"a.txt":"x"}}""", System.Text.Encoding.UTF8, "application/json"),
            "json-no-files" => new StringContent("""{"subjectRef":"s","triggerEventId":"t","files":{}}""", System.Text.Encoding.UTF8, "application/json"),
            "json-broken" => new StringContent("""{"subjectRef":""", System.Text.Encoding.UTF8, "application/json"),
            "form-no-ids" => new MultipartFormDataContent { { new StringContent("x"), "files", "案件資訊.txt" } },
            "form-broken" => new StringContent("x", System.Text.Encoding.UTF8, "multipart/form-data"),
            "form-twice" => new MultipartFormDataContent
            {
                { new StringContent("a"), "subjectRef" }, { new StringContent("b"), "subjectRef" }, { new StringContent("t"), "triggerEventId" },
                { new StringContent("x"), "files", "案件資訊.txt" },
            },
            "json-charset" => Charset(new StringContent("{}", System.Text.Encoding.UTF8, "application/json"), "foo"),
            _ => new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
        using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = content };
        using var response = await client.SendAsync(request, ct);
        var problem = await Problem(response, expected, code, ct);
        if (body == "json-no-files")
            Assert.Equal("files", problem.GetProperty("errors")[0].GetProperty("parameter").GetString());
        if (body.StartsWith("batch-", StringComparison.Ordinal))
            Assert.Equal(0, problem.GetProperty("errors")[0].GetProperty("item").GetInt32());
    }

    [Fact]
    public async Task Batch_runs_items_in_the_background_with_lineage_to_each_case()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = api.CreateClient();
        object Item(string gc) => new
        {
            subjectRef = "subject-" + gc,
            triggerEventId = "batch-" + gc,
            files = GoldenCaseFiles.Read(gc),
        };

        using var posted = await client.PostAsJsonAsync("/api/batches", new[] { Item("GC-11"), Item("GC-12") }, ct);
        Assert.Equal(HttpStatusCode.Accepted, posted.StatusCode);
        var batchId = (await posted.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("batchId").GetString();

        // The default summary view lists only the items not yet succeeded.
        var summary = await Wait.UntilAsync(() => client.GetFromJsonAsync<JsonElement>($"/api/batches/{batchId}", ct),
            b => b.GetProperty("succeeded").GetInt32() == 2, "both batch items to succeed", ct);
        Assert.Equal(0, summary.GetProperty("items").GetArrayLength());
        var batch = await client.GetFromJsonAsync<JsonElement>($"/api/batches/{batchId}?view=full&pageSize=1", ct);
        Assert.Equal(1, batch.GetProperty("items").GetArrayLength());
        var rest = await client.GetFromJsonAsync<JsonElement>($"/api/batches/{batchId}?view=full&pageSize=1&pageToken={batch.GetProperty("nextPageToken").GetString()}", ct);
        Assert.Equal(JsonValueKind.Null, rest.GetProperty("nextPageToken").ValueKind);
        Assert.NotEqual(batch.GetProperty("items")[0].GetProperty("jobId").GetString(), rest.GetProperty("items")[0].GetProperty("jobId").GetString());
        var succeeded = await client.GetFromJsonAsync<JsonElement>($"/api/batches/{batchId}?status=SUCCEEDED", ct);
        Assert.Equal(2, succeeded.GetProperty("items").GetArrayLength());
        foreach (var item in batch.GetProperty("items").EnumerateArray().Concat(rest.GetProperty("items").EnumerateArray()))
        {
            Assert.Equal(1, item.GetProperty("analysisRevision").GetInt32());
            var c = await client.GetFromJsonAsync<JsonElement>($"/api/cases/{item.GetProperty("caseId").GetString()}", ct);
            Assert.Equal("IN_REVIEW", c.GetProperty("case").GetProperty("status").GetString());
        }
    }

    [Fact]
    public async Task Health_check_pings_the_database()
    {
        using var client = api.CreateClient();
        Assert.Equal("Healthy", await client.GetStringAsync("/health", TestContext.Current.CancellationToken));
    }
}
