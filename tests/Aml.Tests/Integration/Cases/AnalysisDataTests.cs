using Aml.Core.Cases;
using Aml.Core.Cases.Codes;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PartiesAndLists.Txt;
using Dapper;
using Aml.Services.Cases;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseService), typeof(ProfileLineage))]
public sealed class AnalysisDataTests : ServiceTestBase
{
    private static Dictionary<string, string> Files(string gc) => GoldenCaseFiles.Read(gc);

    private sealed record AlertRow(long AlertNumber, string ProfileId, string ConditionTypes, string LegalStage, string IdentityDecision, long? Stage3Row, string? HardConflict, string PairResult, string? ReviewPriority);

    private sealed record EvidenceRow(long AlertNumber, string EvidenceGroup, string Direction, string ComparisonStatus, string Strength, string? DetailCode);

    private sealed record ReasonRow(long AlertNumber, string ReasonKind, long Seq, string ReasonCode);

    [Theory]
    [InlineData("GC-01", "UNKNOWN,UNKNOWN")]
    [InlineData("GC-03", "WANTED")]
    [InlineData("GC-12", "INDICTED")]
    public async Task Fact_tables_rebuild_every_decision_in_the_json(string gc, string legalStages)
    {
        var ct = TestContext.Current.CancellationToken;
        var files = Files(gc);
        var c = await _caseService.CreateAsync("s-" + gc, new TriggerEventId("e-" + gc), TxtCaseReader.ReadFiles(files), ct, files);
        var result = (await _cases.GetAnalysisAsync(c.CaseId, 1, ct))!.Result;

        var facts = await FactsAsync(c.CaseId, ct);
        var (alerts, _, reasons) = facts;
        Assert.Equal(result.Alerts.Count, alerts.Count);
        Assert.All(reasons, r => Assert.DoesNotContain(r.ReasonCode, c => c is '(' or '（'));
        Assert.Equal(legalStages, string.Join(",", alerts.Select(h => h.LegalStage)));
        foreach (var (h, i) in result.Alerts.Select((h, i) => (h, i + 1))) AssertRebuilt(h, i, facts);
    }

    private sealed record FactTables(List<AlertRow> Alerts, List<EvidenceRow> Evidence, List<ReasonRow> Reasons);

    private async Task<FactTables> FactsAsync(Core.SharedKernel.Ids.CaseId caseId, CancellationToken ct)
    {
        await using var db = await _db.OpenAsync(ct);
        var key = new { caseId = caseId.ToString() };
        return new(
            (await db.QueryAsync<AlertRow>("SELECT alert_number, profile_id, condition_types, legal_stage, identity_decision, stage3_row, hard_conflict, pair_result, review_priority FROM case_alert WHERE case_id = @caseId ORDER BY alert_number", key)).ToList(),
            (await db.QueryAsync<EvidenceRow>("SELECT alert_number, evidence_group, direction, comparison_status, strength, detail_code FROM alert_evidence WHERE case_id = @caseId", key)).ToList(),
            (await db.QueryAsync<ReasonRow>("SELECT alert_number, reason_kind, seq, reason_code FROM alert_reason WHERE case_id = @caseId ORDER BY alert_number, reason_kind, seq", key)).ToList());
    }

    private static void AssertRebuilt(AlertResult h, int i, FactTables facts)
    {
        var (alerts, evidence, reasons) = facts;
        static string E<T>(T v) where T : struct, Enum => System.Text.Json.JsonNamingPolicy.SnakeCaseUpper.ConvertName(v.ToString());
        string[] Codes(int n, string kind) => reasons.Where(r => r.AlertNumber == n && r.ReasonKind == kind).Select(r => r.ReasonCode).ToArray();
        Assert.Equal(new AlertRow(i, h.Profile.ProfileKey.Id.Value, string.Join(",", h.Conditions.Select(k => E(k.Type))),
            E(h.Conditions.Select(k => k.LegalStage).FirstOrDefault(s => s != LegalStage.Unknown)), E(h.Identity.Decision), h.Identity.Stage3Row, h.Identity.HardConflict, E(h.PairResult),
            h.ReviewPriority is { } p ? E(p) : null), alerts[i - 1]);
        Assert.Equal(h.Identity.Evidence.Values.Select(e => new EvidenceRow(i, E(e.Group), E(e.Direction), E(e.Status), E(e.Strength),
                e.Detail is null ? null : CodeCatalog.Key(e.Detail))).OrderBy(e => e.EvidenceGroup),
            evidence.Where(e => e.AlertNumber == i).OrderBy(e => e.EvidenceGroup));
        Assert.Equal(h.Identity.ReasonCodes, Codes(i, "IDENTITY"));
        Assert.Equal(h.PairReasonCodes, Codes(i, "PAIR"));
        Assert.Equal(h.Disposition.ReasonCodes, Codes(i, "DISPOSITION"));
    }

    [Fact]
    public async Task Lineage_names_the_input_files_rule_versions_and_the_list_version_of_each_profile()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = Files("GC-03");
        const string profile = "名單資料_90000031.txt";
        var at = new DateTimeOffset(2026, 12, 7, 18, 0, 0, TimeSpan.Zero);
        var clock = new ManualTimeProvider(at);
        var c = await new CaseService(_cases, clock, TestDates.Taipei, new ProfileLineage(new ProfileExportReader(), "test", _lists), TestCases.Reading(clock))
            .CreateAsync("s-3", new TriggerEventId("e-3"), TxtCaseReader.ReadFiles(files), ct, files);

        var first = (await _cases.GetAnalysisAsync(c.CaseId, 1, ct))!;
        var lineage = first.Lineage!;
        AssertFromTheCaseFilesAlone(files, lineage);
        Assert.Equal((new DateOnly(2026, 12, 8), at), (lineage.AsOf, first.CreatedAt));
        Assert.Equal(9, first.Quality!.ComparisonCells);

        var changed = files[profile].Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n補充:\t新版本";
        var report = await _listService.ImportAsync(new Dictionary<string, string> { [profile] = changed }, ct);
        Assert.Equal(1, Assert.Single(report.Profiles).Version);
        files[profile] = changed;
        await _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(files), ct, files);

        var use = Assert.Single((await _cases.GetAnalysisAsync(c.CaseId, 2, ct))!.Lineage!.Profiles);
        Assert.Equal(("90000031", AnalysisLineage.ListDatabase, (int?)1), (use.ProfileId.Value, use.Origin, use.ListVersion));
        Assert.NotEqual(lineage.Profiles[0].ContentHash, use.ContentHash);
    }

    private static void AssertFromTheCaseFilesAlone(Dictionary<string, string> files, AnalysisLineage lineage)
    {
        Assert.Equal(files.Keys.Order(StringComparer.Ordinal), lineage.InputFiles.Select(f => f.Name));
        Assert.All(lineage.InputFiles, f => Assert.Matches("^[0-9A-F]{64}$", f.Sha256));
        Assert.Equal(("source-policy-0.5", CodeCatalog.Version, StoredFormat.Version),
            (lineage.SourcePolicyVersion, lineage.CodeCatalogVersion, lineage.SchemaVersion));
        Assert.Equal(new ProfileUse(new("90000031"), AnalysisLineage.CaseFiles, null, lineage.Profiles[0].ContentHash), Assert.Single(lineage.Profiles));
    }

    [Fact]
    public async Task Lineage_names_the_news_models_only_when_they_read_an_article_of_an_alert()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = Files("GC-03");
        var input = TxtCaseReader.ReadFiles(files);
        var news = new Core.PartiesAndLists.Profiles.NewsItem("d1", "測試新聞", "某報", null, "王大明遭起訴。");
        var withNews = input with { NewsByProfileId = new Dictionary<ProfileId, IReadOnlyList<Core.PartiesAndLists.Profiles.NewsItem>> { [new("90000031")] = [news] } };
        var model = new FakeNewsModel(new Dictionary<string, string> { ["王大明"] = "PER-Suspect" });
        var service = TestCases.Service(_cases, TimeProvider.System, TestCases.Reading(TimeProvider.System, model));

        var read = await service.CreateAsync("s-n", new TriggerEventId("e-n"), withNews, ct, files);
        var none = await service.CreateAsync("s-0", new TriggerEventId("e-0"), input with { NewsByProfileId = new Dictionary<ProfileId, IReadOnlyList<Core.PartiesAndLists.Profiles.NewsItem>>() }, ct, files);

        var revision = (await _cases.GetAnalysisAsync(read.CaseId, 1, ct))!;
        Assert.Equal("ner:test ev:test", revision.Lineage!.NewsModelVersion);
        Assert.Equal(["王大明"], revision.Explanation.Alerts.Single().NewsDigests[0].Model!.Entities.Select(e => e.Name));
        Assert.Null((await _cases.GetAnalysisAsync(none.CaseId, 1, ct))!.Lineage!.NewsModelVersion);
    }

    private sealed class DigestReadings(params NewsDigestReading[] digests) : INewsStageReadings
    {
        public bool ReadsDigests => true;

        public Task<IReadOnlyDictionary<string, NewsReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, NewsReading>>(requests.ToDictionary(r => r.ReadingKey, _ => new NewsReading(null, digests)));
    }

    [Fact]
    public async Task Lineage_takes_the_news_model_version_of_a_later_digest_when_the_first_has_none()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = Files("GC-03");
        Core.PartiesAndLists.Profiles.NewsItem News(string id) => new(id, "測試新聞", "某報", null, "王大明遭起訴。");
        var input = TxtCaseReader.ReadFiles(files) with
        {
            NewsByProfileId = new Dictionary<ProfileId, IReadOnlyList<Core.PartiesAndLists.Profiles.NewsItem>> { [new("90000031")] = [News("d1"), News("d2")] },
        };
        var readings = new DigestReadings(new([], []), new([], [], new("ner:later ev:later", [])));
        var service = TestCases.Service(_cases, TimeProvider.System, TestCases.Reading(readings));

        var created = await service.CreateAsync("s-l", new TriggerEventId("e-l"), input, ct, files);

        var revision = (await _cases.GetAnalysisAsync(created.CaseId, 1, ct))!;
        Assert.Equal([null, "ner:later ev:later"], revision.Explanation.Alerts.Single().NewsDigests.Select(d => d.Model?.Version));
        Assert.Equal("ner:later ev:later", revision.Lineage!.NewsModelVersion);
    }
}
