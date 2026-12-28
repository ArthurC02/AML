using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Cases.Intake;
using static Aml.Tests.ListSearchFiles;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseListSearch), typeof(CaseService))]
public sealed class ListSearchCaseTests : ServiceTestBase
{
    private async Task ImportAsync(params (string Id, string Text)[] profiles) =>
        Assert.Empty((await _listService.ImportAsync(profiles.ToDictionary(p => FileName(p.Id), p => p.Text), TestContext.Current.CancellationToken)).Rejected);

    private async Task<CaseRecord> CreateWithSearchAsync(Dictionary<string, string> files, string subjectRef)
    {
        var ct = TestContext.Current.CancellationToken;
        var added = await CaseListSearch.FilesAsync(_listService, TxtCaseReader.ReadFiles(files).Subject, files.Keys, ct);
        var all = files.Concat(added).ToDictionary(f => f.Key, f => f.Value);
        return await _caseService.CreateAsync(subjectRef, new TriggerEventId("event"), TxtCaseReader.ReadFiles(all), ct, all);
    }

    private async Task<AnalysisRecord> LatestAsync(CaseId caseId)
    {
        var ct = TestContext.Current.CancellationToken;
        var c = (await _cases.GetAsync(caseId, ct))!;
        return (await _cases.GetAnalysisAsync(caseId, c.CurrentRevision, ct))!;
    }

    [Fact]
    public async Task A_profile_holding_the_customers_taiwan_id_is_found_by_document_and_matched_by_the_direct_document_rule()
    {
        await ImportAsync(("701", Profile("701", ["張文華"], ["Wen-hua|Chang"], NationalId)), ("702", Profile("702", ["李大同"], [])));
        var c = await CreateWithSearchAsync(Case("張文華", "CHANG WEN HUA", NationalId), "s-doc");

        var a = await LatestAsync(c.CaseId);
        var alert = Assert.Single(a.Result.Alerts);
        Assert.Equal(("DJ:701", 0, IdentityDecision.Match), (alert.Profile.ProfileKey.ToString(), alert.CandidateRows, alert.Identity.Decision));
        Assert.Contains(DirectDocumentMatch.Reason, alert.Identity.ReasonCodes);
        Assert.Equal([("DJ:701", ProfileIndex.Document, RetrievalMode.IndexSearch)], a.Result.Retrieved!.Select(r => (r.ProfileKey.ToString(), r.Route, r.Mode)));
        Assert.Equal(ScreeningAssessment.Hit, a.CaseResult);
    }

    [Fact]
    public async Task A_chinese_only_customer_finds_a_profile_holding_only_the_romanized_name_by_reading()
    {
        await ImportAsync(("711", Profile("711", [], ["Wen-hua|Chang"])));
        var c = await CreateWithSearchAsync(Case("張文華"), "s-reading");

        var a = await LatestAsync(c.CaseId);
        var alert = Assert.Single(a.Result.Alerts);
        Assert.Equal(("DJ:711", ProfileIndex.Reading), (alert.Profile.ProfileKey.ToString(), Assert.Single(a.Result.Retrieved!).Route));
        Assert.Equal(IdentityDecision.Review, alert.Identity.Decision);
    }

    [Fact]
    public async Task A_customer_without_a_namesake_in_the_list_has_no_alerts_and_an_empty_search()
    {
        await ImportAsync(("721", Profile("721", ["李大同"], ["Ta-tung|Li"])));
        var c = await CreateWithSearchAsync(Case("張文華"), "s-none");

        var a = await LatestAsync(c.CaseId);
        Assert.Empty(a.Result.Alerts);
        Assert.Empty(a.Result.Retrieved!);
        Assert.Equal(ScreeningAssessment.NoHit, a.CaseResult);
    }

    [Fact]
    public async Task A_reanalysis_of_the_stored_input_screens_the_pinned_candidates_not_a_profile_added_to_the_list_since()
    {
        var ct = TestContext.Current.CancellationToken;
        await ImportAsync(("731", Profile("731", ["張文華"], [])));
        var c = await CreateWithSearchAsync(Case("張文華"), "s-pinned");
        Assert.Equal(["DJ:731"], (await LatestAsync(c.CaseId)).Result.Alerts.Select(h => h.Profile.ProfileKey.ToString()));

        await ImportAsync(("732", Profile("732", ["張文華"], [])));
        var stored = (await _cases.LatestInputAsync(c.CaseId, ct))!;
        var after = (await _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(stored), ct, stored))!;

        Assert.Equal(2, after.CurrentRevision);
        var a = await LatestAsync(c.CaseId);
        Assert.Equal(["DJ:731"], a.Result.Alerts.Select(h => h.Profile.ProfileKey.ToString()));
        Assert.Equal(["DJ:731"], a.Result.Retrieved!.Select(r => r.ProfileKey.ToString()));
        Assert.Equal(["DJ:731"], (await _caseCandidates.GetAsync(c.CaseId, CandidateSource.ListSearch, 10, ct))!.Select(r => r.ProfileKey.ToString()));
    }

    [Fact]
    public async Task A_changed_profile_leaves_existing_cases_alone_and_a_new_case_reads_its_new_version()
    {
        var ct = TestContext.Current.CancellationToken;
        await ImportAsync(("733", Profile("733", ["張文華"], [])));
        var old = await CreateWithSearchAsync(Case("張文華"), "s-old");
        var before = (await _cases.LatestInputAsync(old.CaseId, ct))!;

        var changed = Profile("733", ["張文華"], [], dob: "1980/5");
        var report = await _listService.ImportAsync(new Dictionary<string, string> { [FileName("733")] = changed }, ct);

        Assert.Equal((2, true), (Assert.Single(report.Profiles).Version, report.Profiles[0].Changed));
        Assert.Equal(1, (await _cases.GetAsync(old.CaseId, ct))!.CurrentRevision);
        Assert.Equal(before, (await _cases.LatestInputAsync(old.CaseId, ct))!);
        await using (var conn = await _db.OpenAsync(ct))
            Assert.Equal(0, await Dapper.SqlMapper.ExecuteScalarAsync<long>(conn, "SELECT COUNT(*) FROM job"));

        var fresh = await CreateWithSearchAsync(Case("張文華"), "s-new");
        Assert.Equal(changed, (await _cases.LatestInputAsync(fresh.CaseId, ct))![FileName("733")]);
        var use = Assert.Single((await _cases.GetAnalysisAsync(fresh.CaseId, 1, ct))!.Lineage!.Profiles);
        Assert.Equal(("733", AnalysisLineage.ListDatabase, (int?)2), (use.ProfileId.Value, use.Origin, use.ListVersion));
    }

    [Fact]
    public async Task Without_the_search_a_case_with_an_empty_table_has_no_alerts_whatever_the_list_holds()
    {
        var ct = TestContext.Current.CancellationToken;
        await ImportAsync(("741", Profile("741", ["張文華"], [], NationalId)));
        var files = Case("張文華", nationalId: NationalId);
        var c = await _caseService.CreateAsync("s-off", new TriggerEventId("event"), TxtCaseReader.ReadFiles(files), ct, files);

        var a = await LatestAsync(c.CaseId);
        Assert.Empty(a.Result.Alerts);
        Assert.Null(a.Result.Retrieved);
        Assert.Empty((await _caseCandidates.GetAsync(c.CaseId, CandidateSource.ListSearch, 10, ct))!);
    }

    [Fact]
    public async Task The_banks_file_of_a_table_row_wins_and_a_missing_one_is_filled_from_the_list_database()
    {
        var ct = TestContext.Current.CancellationToken;
        await ImportAsync(("751", Profile("751", ["張文華"], [])), ("752", Profile("752", ["張文華"], [])));
        var files = Case("張文華", tableRows: ["751", "752"]);
        files[FileName("751")] = Profile("751", ["張文華"], [], dob: "1980");

        var added = await CaseListSearch.FilesAsync(_listService, TxtCaseReader.ReadFiles(files).Subject, files.Keys, ct);
        Assert.Equal([ListSearchFile.FileName, FileName("752")], added.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_legal_persons_tax_registration_finds_the_entity_holding_it_and_the_equal_number_makes_the_case_a_hit()
    {
        await ImportAsync(("761", EntityProfile("761", "福爾摩沙貿易有限公司", "24536817")));
        var c = await CreateWithSearchAsync(Case("範例公司", "Formosa Trading Co.", taxId: "24536817"), "s-entity");

        var a = await LatestAsync(c.CaseId);
        Assert.Equal([("DJ:761", ProfileIndex.Document)], a.Result.Retrieved!.Select(r => (r.ProfileKey.ToString(), r.Route)));
        var alert = Assert.Single(a.Result.Alerts);
        Assert.Equal((IdentityDecision.Match, ScreeningAssessment.Hit), (alert.Identity.Decision, alert.PairResult));
        Assert.Equal([ReasonCodes.DirectEntityIdentifierMatch, ReasonCodes.EntityIdentifierAgreement], alert.Identity.ReasonCodes);
        var differ = "登記號碼相同，但名稱不完全相同：受檢對象「範例公司」、「Formosa Trading Co.」；名單 DJ:761「福爾摩沙貿易有限公司」；依登記號碼判定為同一實體，請留意名稱差異（更名、譯名或分支機構）";
        Assert.Equal(differ, alert.Identity.Evidence[EvidenceGroup.EntityIdentifier].Note);
        var explained = Assert.Single(a.Explanation!.Alerts);
        Assert.StartsWith($"身分判斷：是同一實體（MATCH），名單與受檢對象的登記號碼及登記國相同，號碼符合該國格式（台灣為統一編號檢查碼），雙方沒有同一登記處的其他號碼（{differ}）；對外結果：符合（HIT）", explained.Summary.Conclusion, StringComparison.Ordinal);
        Assert.Equal([new EvidenceLine(EvidenceGroup.EntityIdentifier, ComparisonStatus.Exact, Strength.Unique, null)], CaseViews.Alert(c.CaseId, a.Revision, explained).DecisiveEvidence);
        Assert.Equal((ScreeningAssessment.Hit, CaseStatus.InReview), (a.CaseResult, (await _cases.GetAsync(c.CaseId, TestContext.Current.CancellationToken))!.Status));
    }

    [Fact]
    public async Task A_legal_person_finds_list_organisations_without_a_number_by_name_and_each_is_review_on_its_name_alone()
    {
        await ImportAsync(("801", EntityProfile("801", "鼎盛資產管理股份有限公司", null)), ("802", EntityProfile("802", "鼎盛資產管理有限公司台中分公司", null)),
            ("803", EntityProfile("803", "宏遠投資股份有限公司", null)), ("804", Profile("804", ["鼎盛資產管理有限公司"], [])));
        var c = await CreateWithSearchAsync(Case("鼎盛資產管理股份有限公司", "Dingsheng Asset Management Co., Ltd.", taxId: "53917462"), "s-org-name");

        var a = await LatestAsync(c.CaseId);
        Assert.Equal([("DJ:801", ProfileIndex.ExactAlias), ("DJ:802", ProfileIndex.OrganisationStem)], a.Result.Retrieved!.Select(r => (r.ProfileKey.ToString(), r.Route)));
        Assert.Equal(
            [("DJ:801", IdentityDecision.Review, (int?)Stage3Rows.PartialSupport, ReasonCodes.EntityNameAgreement, ComparisonStatus.Exact, EvidenceDetails.OrgNameFull),
             ("DJ:802", IdentityDecision.Review, Stage3Rows.PartialSupport, ReasonCodes.EntityNameAgreement, ComparisonStatus.Partial, EvidenceDetails.OrgNameStem)],
            a.Result.Alerts.Select(h => (h.Profile.ProfileKey.ToString(), h.Identity.Decision, h.Identity.Stage3Row, string.Join(",", h.Identity.ReasonCodes),
                h.Identity.Evidence[EvidenceGroup.Name].Status, h.Identity.Evidence[EvidenceGroup.Name].Detail)));
    }
}
