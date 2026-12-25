using Aml.Core.Cases;
using Aml.Core.Cases.Codes;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PartiesAndLists.Txt;
using Dapper;
using Aml.Services.Cases;

namespace Aml.Tests.Integration.Cases;

/// <summary>AI-ready data of a stored revision: the fact tables agree with the JSON, and the lineage names what it was computed from.</summary>
[Integration(typeof(CaseService), typeof(ProfileLineage))]
public sealed class AnalysisDataTests : ServiceTestBase
{
    private static Dictionary<string, string> Files(string gc) => GoldenCaseFiles.Read(gc);

    private sealed record HitRow(long HitNumber, string ProfileId, string ConditionTypes, string LegalStage, string IdentityDecision, long? Stage3Row, string? HardConflict, string PairResult, string? ReviewPriority);

    private sealed record EvidenceRow(long HitNumber, string EvidenceGroup, string Direction, string ComparisonStatus, string Strength, string? DetailCode);

    private sealed record ReasonRow(long HitNumber, string ReasonKind, long Seq, string ReasonCode);

    [Theory]
    [InlineData("GC-01", "UNKNOWN,UNKNOWN")]
    [InlineData("GC-02", "ALLEGED")]
    [InlineData("GC-03", "WANTED")]
    [InlineData("GC-11", "UNKNOWN")]
    [InlineData("GC-12", "INDICTED")]
    public async Task Fact_tables_rebuild_every_decision_in_the_json(string gc, string legalStages)
    {
        var ct = TestContext.Current.CancellationToken;
        var files = Files(gc);
        var c = await _caseService.CreateAsync("s-" + gc, new TriggerEventId("e-" + gc), TxtCaseReader.ReadFiles(files), ct, files);
        var result = (await _cases.GetAnalysisAsync(c.CaseId, 1, ct))!.Result;

        await using var db = await _db.OpenAsync(ct);
        var key = new { caseId = c.CaseId.ToString() };
        var hits = (await db.QueryAsync<HitRow>("SELECT hit_number, profile_id, condition_types, legal_stage, identity_decision, stage3_row, hard_conflict, pair_result, review_priority FROM case_hit WHERE case_id = @caseId ORDER BY hit_number", key)).ToList();
        var evidence = (await db.QueryAsync<EvidenceRow>("SELECT hit_number, evidence_group, direction, comparison_status, strength, detail_code FROM hit_evidence WHERE case_id = @caseId", key)).ToList();
        var reasons = (await db.QueryAsync<ReasonRow>("SELECT hit_number, reason_kind, seq, reason_code FROM hit_reason WHERE case_id = @caseId ORDER BY hit_number, reason_kind, seq", key)).ToList();
        static string E<T>(T v) where T : struct, Enum => System.Text.Json.JsonNamingPolicy.SnakeCaseUpper.ConvertName(v.ToString());
        string[] Codes(int n, string kind) => reasons.Where(r => r.HitNumber == n && r.ReasonKind == kind).Select(r => r.ReasonCode).ToArray();

        Assert.Equal(result.Hits.Count, hits.Count);
        // A stored reason code is a bare catalog code, so SQL finds it by equality: no detail in brackets.
        Assert.All(reasons, r => Assert.DoesNotContain(r.ReasonCode, c => c is '(' or '（'));
        Assert.Equal(legalStages, string.Join(",", hits.Select(h => h.LegalStage)));
        foreach (var (h, i) in result.Hits.Select((h, i) => (h, i + 1)))
        {
            Assert.Equal(new HitRow(i, h.Profile.ProfileKey.Id.Value, string.Join(",", h.Conditions.Select(k => E(k.Type))),
                E(h.Conditions.Select(k => k.LegalStage).FirstOrDefault(s => s != LegalStage.Unknown)), E(h.Identity.Decision), h.Identity.Stage3Row, h.Identity.HardConflict, E(h.PairResult),
                h.ReviewPriority is { } p ? E(p) : null), hits[i - 1]);
            Assert.Equal(h.Identity.Evidence.Values.Select(e => new EvidenceRow(i, E(e.Group), E(e.Direction), E(e.Status), E(e.Strength),
                    e.Detail is null ? null : CodeCatalog.Key(e.Detail))).OrderBy(e => e.EvidenceGroup),
                evidence.Where(e => e.HitNumber == i).OrderBy(e => e.EvidenceGroup));
            Assert.Equal(h.Identity.ReasonCodes, Codes(i, "IDENTITY"));
            Assert.Equal(h.PairReasonCodes, Codes(i, "PAIR"));
            Assert.Equal(h.Disposition.ReasonCodes, Codes(i, "DISPOSITION"));
        }
    }

    [Fact]
    public async Task Lineage_names_the_input_files_rule_versions_and_the_list_version_of_each_profile()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = Files("GC-03");
        const string profile = "名單資料_90000031.txt";
        // 2026-12-07T18:00Z is 2026-12-08 02:00 in Taipei, inside the eight hours each day when the UTC and the bank's dates differ.
        var at = new DateTimeOffset(2026, 12, 7, 18, 0, 0, TimeSpan.Zero);
        var c = await new Services.Cases.CaseService(_cases, new ManualTimeProvider(at), TestDates.Taipei, "test", new Services.Cases.ProfileLineage(new ProfileExportReader(), _lists))
            .CreateAsync("s-3", new TriggerEventId("e-3"), TxtCaseReader.ReadFiles(files), ct, files);

        var first = (await _cases.GetAnalysisAsync(c.CaseId, 1, ct))!;
        var lineage = first.Lineage!;
        Assert.Equal(files.Keys.Order(StringComparer.Ordinal), lineage.InputFiles.Select(f => f.Name));
        Assert.All(lineage.InputFiles, f => Assert.Matches("^[0-9A-F]{64}$", f.Sha256));
        Assert.Equal(("source-policy-0.5", CodeCatalog.Version, StoredFormat.Version),
            (lineage.SourcePolicyVersion, lineage.CodeCatalogVersion, lineage.SchemaVersion));
        Assert.Equal(new ProfileUse(new("90000031"), AnalysisLineage.CaseFiles, null, lineage.Profiles[0].ContentHash), Assert.Single(lineage.Profiles));
        // The analysis date is the bank's local date of the instant it ran (Analysis:TimeZone), not the UTC day it was stored.
        Assert.Equal((new DateOnly(2026, 12, 8), at), (lineage.AsOf, first.CreatedAt));
        Assert.Equal(9, first.Quality!.ComparisonCells);

        // The list database gets a changed version; a re-analysis sending that content records that version.
        var changed = files[profile].Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n補充:\t新版本";
        var report = await _listService.ImportAsync(new Dictionary<string, string> { [profile] = changed }, ct);
        Assert.Equal(1, Assert.Single(report.Profiles).Version);
        files[profile] = changed;
        await _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(files), ct, files);

        var use = Assert.Single((await _cases.GetAnalysisAsync(c.CaseId, 2, ct))!.Lineage!.Profiles);
        Assert.Equal(("90000031", AnalysisLineage.ListDatabase, (int?)1), (use.ProfileId.Value, use.Origin, use.ListVersion));
        Assert.NotEqual(lineage.Profiles[0].ContentHash, use.ContentHash);
    }

    [Fact]
    public async Task Lineage_names_the_news_models_only_when_they_read_an_article_of_a_hit()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = Files("GC-03");
        var input = TxtCaseReader.ReadFiles(files);
        var news = new Core.PartiesAndLists.Profiles.NewsItem(new("90000031"), "d1", "測試新聞", "某報", null, "王大明遭起訴。");
        var withNews = input with { NewsByProfileId = new Dictionary<ProfileId, IReadOnlyList<Core.PartiesAndLists.Profiles.NewsItem>> { [new("90000031")] = [news] } };
        var model = new FakeNewsModel(new Dictionary<string, string> { ["王大明"] = "PER-Suspect" });
        var service = new Services.Cases.CaseService(_cases, TimeProvider.System, TestDates.Taipei, "test", new Services.Cases.ProfileLineage(FakeProfileExports.AsIs), newsModel: model);

        var read = await service.CreateAsync("s-n", new TriggerEventId("e-n"), withNews, ct, files);
        var none = await service.CreateAsync("s-0", new TriggerEventId("e-0"), input with { NewsByProfileId = new Dictionary<ProfileId, IReadOnlyList<Core.PartiesAndLists.Profiles.NewsItem>>() }, ct, files);

        var revision = (await _cases.GetAnalysisAsync(read.CaseId, 1, ct))!;
        Assert.Equal("ner:test ev:test", revision.Lineage!.NewsModelVersion);
        Assert.Equal(["王大明"], revision.Explanation!.Hits.Single().NewsDigest!.Model!.Entities.Select(e => e.Name));
        Assert.Null((await _cases.GetAnalysisAsync(none.CaseId, 1, ct))!.Lineage!.NewsModelVersion);
    }
}
