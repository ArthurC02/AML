using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PartiesAndLists.Txt;
using Aml.Services.Cases;
using Aml.Services.Cases.Intake;
using Aml.Services.PartiesAndLists;
using static Aml.Tests.ListSearchFiles;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// A Case asking for the list search, on SQLite (identity-adjudication.md#retrieval-modes): the candidate table is empty, so
/// every hit comes from the list database; the candidates and their Profile texts are pinned into the Case's input, so a
/// re-analysis of the stored input screens the same candidates. Invented names and numbers.
/// </summary>
[Integration(typeof(CaseListSearch), typeof(CaseService))]
public sealed class ListSearchCaseTests : ServiceTestBase
{
    private async Task ImportAsync(params (string Id, string Text)[] profiles) =>
        Assert.Empty((await _listService.ImportAsync(profiles.ToDictionary(p => FileName(p.Id), p => p.Text), TestContext.Current.CancellationToken)).Rejected);

    /// <summary>What the API does for searchList: read the subject, add the search's files, read the whole input again.</summary>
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
        var hit = Assert.Single(a.Result.Hits);
        Assert.Equal(("DJ:701", 0, IdentityDecision.Match), (hit.Profile.ProfileKey.ToString(), hit.CandidateRows, hit.Identity.Decision));
        Assert.Contains(DirectDocumentMatch.Reason, hit.Identity.ReasonCodes);
        Assert.Equal([("DJ:701", ProfileIndex.Document, RetrievalMode.IndexSearch)], a.Result.Retrieved!.Select(r => (r.ProfileKey.ToString(), r.Route, r.Mode)));
        Assert.Equal(ScreeningAssessment.Hit, a.CaseResult);
    }

    [Fact]
    public async Task A_chinese_only_customer_finds_a_profile_holding_only_the_romanized_name_by_reading()
    {
        await ImportAsync(("711", Profile("711", [], ["Wen-hua|Chang"])));
        var c = await CreateWithSearchAsync(Case("張文華"), "s-reading");

        var a = await LatestAsync(c.CaseId);
        var hit = Assert.Single(a.Result.Hits);
        Assert.Equal(("DJ:711", ProfileIndex.Reading), (hit.Profile.ProfileKey.ToString(), Assert.Single(a.Result.Retrieved!).Route));
        // Same DOB and gender, names across scripts, no document on the Profile: the rules leave it to a reviewer.
        Assert.Equal(IdentityDecision.Review, hit.Identity.Decision);
    }

    [Fact]
    public async Task A_customer_without_a_namesake_in_the_list_has_no_hits_and_an_empty_search()
    {
        await ImportAsync(("721", Profile("721", ["李大同"], ["Ta-tung|Li"])));
        var c = await CreateWithSearchAsync(Case("張文華"), "s-none");

        var a = await LatestAsync(c.CaseId);
        Assert.Empty(a.Result.Hits);
        Assert.Empty(a.Result.Retrieved!);
        Assert.Equal(ScreeningAssessment.NoHit, a.CaseResult);
    }

    [Fact]
    public async Task A_reanalysis_of_the_stored_input_screens_the_pinned_candidates_not_a_profile_added_to_the_list_since()
    {
        var ct = TestContext.Current.CancellationToken;
        await ImportAsync(("731", Profile("731", ["張文華"], [])));
        var c = await CreateWithSearchAsync(Case("張文華"), "s-pinned");
        Assert.Equal(["DJ:731"], (await LatestAsync(c.CaseId)).Result.Hits.Select(h => h.Profile.ProfileKey.ToString()));

        // A namesake enters the list; the stored files are sent again without searchList: the pinned search stands.
        await ImportAsync(("732", Profile("732", ["張文華"], [])));
        var stored = (await _cases.LatestInputAsync(c.CaseId, ct))!;
        var after = (await _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(stored), ct, stored))!;

        Assert.Equal(2, after.CurrentRevision);
        var a = await LatestAsync(c.CaseId);
        Assert.Equal(["DJ:731"], a.Result.Hits.Select(h => h.Profile.ProfileKey.ToString()));
        Assert.Equal(["DJ:731"], a.Result.Retrieved!.Select(r => r.ProfileKey.ToString()));
        Assert.Equal(["DJ:731"], (await _caseCandidates.GetAsync(c.CaseId, CandidateSource.ListSearch, 10, ct))!.Select(r => r.ProfileKey.ToString()));
    }

    // The bank raises a new Case for every event (decisions.md#application-persistence-and-batch): a changed Profile writes
    // no revision and queues no job for the Cases that used it, and the next Case searching the list reads the new version.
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
    public async Task Without_the_search_a_case_with_an_empty_table_has_no_hits_whatever_the_list_holds()
    {
        var ct = TestContext.Current.CancellationToken;
        await ImportAsync(("741", Profile("741", ["張文華"], [], NationalId)));
        var files = Case("張文華", nationalId: NationalId);
        var c = await _caseService.CreateAsync("s-off", new TriggerEventId("event"), TxtCaseReader.ReadFiles(files), ct, files);

        var a = await LatestAsync(c.CaseId);
        Assert.Empty(a.Result.Hits);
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
        // The equal registration number (24536817, a valid 統一編號: 2,8,5,6,6,16→7,4,7 = 45) of an Entity record is MATCH
        // whatever the names (user, 2026-12-08), the SIP condition HIT: MATCH × HIT is HIT, the Case HIT and in review, and the
        // identifier's note says the names differ.
        var hit = Assert.Single(a.Result.Hits);
        Assert.Equal((IdentityDecision.Match, ScreeningAssessment.Hit), (hit.Identity.Decision, hit.PairResult));
        Assert.Equal([ReasonCodes.DirectEntityIdentifierMatch, ReasonCodes.EntityIdentifierAgreement], hit.Identity.ReasonCodes);
        var differ = "登記號碼相同，但名稱不完全相同：受檢對象「範例公司」、「Formosa Trading Co.」；名單 DJ:761「福爾摩沙貿易有限公司」；依登記號碼判定為同一實體，請留意名稱差異（更名、譯名或分支機構）";
        Assert.Equal(differ, hit.Identity.Evidence[EvidenceGroup.EntityIdentifier].Note);
        // The reader sees it: the conclusion names the rule and the difference, the summary view the identifier as decisive.
        var explained = Assert.Single(a.Explanation!.Hits);
        Assert.StartsWith($"身分判斷：是同一實體（MATCH），名單與受檢對象的登記號碼及登記國相同，號碼符合該國格式（台灣為統一編號檢查碼），雙方沒有同一登記處的其他號碼（{differ}）；對外結果：符合（HIT）", explained.Summary.Conclusion, StringComparison.Ordinal);
        Assert.Equal([new EvidenceLine(EvidenceGroup.EntityIdentifier, ComparisonStatus.Exact, Strength.Unique, null)], CaseViews.Hit(c.CaseId, a.Revision, explained).DecisiveEvidence);
        Assert.Equal((ScreeningAssessment.Hit, CaseStatus.InReview), (a.CaseResult, (await _cases.GetAsync(c.CaseId, TestContext.Current.CancellationToken))!.Status));
    }

    [Fact]
    public async Task A_legal_person_finds_list_organisations_without_a_number_by_name_and_each_is_review_on_its_name_alone()
    {
        // No number on any Profile (identity-adjudication.md#organisation-name-comparison): the same full name is found by the
        // exact tier, a branch under another legal form by the stem route; another firm and a Person record with the same
        // stem are no candidates.
        await ImportAsync(("801", EntityProfile("801", "鼎盛資產管理股份有限公司", null)), ("802", EntityProfile("802", "鼎盛資產管理有限公司台中分公司", null)),
            ("803", EntityProfile("803", "宏遠投資股份有限公司", null)), ("804", Profile("804", ["鼎盛資產管理有限公司"], [])));
        var c = await CreateWithSearchAsync(Case("鼎盛資產管理股份有限公司", "Dingsheng Asset Management Co., Ltd.", taxId: "53917462"), "s-org-name");

        var a = await LatestAsync(c.CaseId);
        Assert.Equal([("DJ:801", ProfileIndex.ExactAlias), ("DJ:802", ProfileIndex.OrganisationStem)], a.Result.Retrieved!.Select(r => (r.ProfileKey.ToString(), r.Route)));
        // A name alone concludes nothing: REVIEW, ENTITY_NAME_AGREEMENT on row 5, the organisation name comparison in the NAME evidence.
        Assert.Equal(
            [("DJ:801", IdentityDecision.Review, (int?)Stage3Rows.PartialSupport, ReasonCodes.EntityNameAgreement, ComparisonStatus.Exact, EvidenceDetails.OrgNameFull),
             ("DJ:802", IdentityDecision.Review, Stage3Rows.PartialSupport, ReasonCodes.EntityNameAgreement, ComparisonStatus.Partial, EvidenceDetails.OrgNameStem)],
            a.Result.Hits.Select(h => (h.Profile.ProfileKey.ToString(), h.Identity.Decision, h.Identity.Stage3Row, string.Join(",", h.Identity.ReasonCodes),
                h.Identity.Evidence[EvidenceGroup.Name].Status, h.Identity.Evidence[EvidenceGroup.Name].Detail)));
    }

    // ---- one list version per search (a hooked store imports between the reads) ----

    /// <summary>The real store, running <see cref="BeforeLatest"/> and <see cref="BeforeVersion"/> before those reads.</summary>
    private sealed class HookedListStore(Aml.Services.Ports.IListStore inner) : Aml.Services.Ports.IListStore
    {
        public Func<Task>? BeforeLatest { get; set; }
        public Func<int, Task>? BeforeVersion { get; set; }
        private int _versionReads;

        public Task<(Aml.Services.Ports.ListProfileRecord Current, bool Changed)> CaptureAsync(ProfileId profileId, string contentHash, string sourceText,
            DateTimeOffset now, CancellationToken ct) => inner.CaptureAsync(profileId, contentHash, sourceText, now, ct);

        public async Task<IReadOnlyList<Aml.Services.Ports.ListProfileRecord>> LatestAsync(CancellationToken ct)
        {
            if (BeforeLatest is { } hook) await hook();
            return await inner.LatestAsync(ct);
        }

        public Task<IReadOnlyList<Aml.Services.Ports.ListProfileRecord>> HistoryAsync(ProfileId profileId, CancellationToken ct) => inner.HistoryAsync(profileId, ct);

        public Task<IReadOnlyList<Aml.Services.Ports.ListContentVersion>> ContentVersionsAsync(IReadOnlyCollection<ProfileId> profileIds, CancellationToken ct) =>
            inner.ContentVersionsAsync(profileIds, ct);

        public async Task<long> VersionAsync(CancellationToken ct)
        {
            if (BeforeVersion is { } hook) await hook(++_versionReads);
            return await inner.VersionAsync(ct);
        }
    }

    private (HookedListStore Store, ListService Service) Hooked()
    {
        var store = new HookedListStore(_lists);
        return (store, new ListService(store, new ProfileExportReader(), TimeProvider.System));
    }

    /// <summary>The snapshot's version is the store's, and every candidate and pinned text is that version's.</summary>
    private async Task AssertOneVersionAsync(IReadOnlyDictionary<string, string> added)
    {
        var ct = TestContext.Current.CancellationToken;
        var snapshot = ListSearch.Read(added[ListSearchFile.FileName]);
        Assert.Equal(await _lists.VersionAsync(ct), snapshot.ListVersion);
        var latest = (await _lists.LatestAsync(ct)).ToDictionary(r => r.ProfileId, r => r.SourceText);
        var expected = new ProfileIndex(latest.Values.Select(ProfileExportReader.ParseProfile)).Candidates(["張文華"], [new Aml.Core.PartiesAndLists.Document("TW_NATIONAL_ID", NationalId)]);
        Assert.Equal(expected.Select(c => c.ProfileKey.ToString()), snapshot.Candidates.Select(c => c.ProfileKey.ToString()));
        foreach (var c in snapshot.Candidates) Assert.Equal(latest[c.ProfileId], added[FileName(c.ProfileId.Value)]);
    }

    [Fact]
    public async Task A_profile_changed_while_the_list_is_read_gives_a_snapshot_of_one_version()
    {
        var ct = TestContext.Current.CancellationToken;
        await ImportAsync(("771", Profile("771", ["張文華"], [], NationalId)));
        var (store, service) = Hooked();
        // After the index's Profiles are read: the found Profile becomes another person.
        store.BeforeVersion = async n => { if (n == 2) await ImportAsync(("771", Profile("771", ["李大同"], [], dob: "1950/1/1"))); };

        var added = await CaseListSearch.FilesAsync(service, TxtCaseReader.ReadFiles(Case("張文華", nationalId: NationalId)).Subject, [], ct);
        await AssertOneVersionAsync(added);
        Assert.Empty(ListSearch.Read(added[ListSearchFile.FileName]).Candidates);
    }

    [Fact]
    public async Task A_profile_added_between_the_version_and_the_profiles_is_never_labelled_with_the_earlier_version()
    {
        var ct = TestContext.Current.CancellationToken;
        await ImportAsync(("781", Profile("781", ["李大同"], [])));
        var (store, service) = Hooked();
        var once = true;
        store.BeforeLatest = async () => { if (once) { once = false; await ImportAsync(("782", Profile("782", ["張文華"], []))); } };

        var added = await CaseListSearch.FilesAsync(service, TxtCaseReader.ReadFiles(Case("張文華")).Subject, [], ct);
        await AssertOneVersionAsync(added);
        Assert.Equal(["DJ:782"], ListSearch.Read(added[ListSearchFile.FileName]).Candidates.Select(c => c.ProfileKey.ToString()));
    }

    [Fact]
    public async Task A_list_that_keeps_changing_fails_the_search_rather_than_pin_a_torn_snapshot()
    {
        var ct = TestContext.Current.CancellationToken;
        var (store, service) = Hooked();
        var n = 0;
        store.BeforeLatest = () => ImportAsync(($"79{n}", Profile($"79{n++}", ["張文華"], [])));

        await Assert.ThrowsAsync<ListChangingException>(() => CaseListSearch.FilesAsync(service, TxtCaseReader.ReadFiles(Case("張文華")).Subject, [], ct));
        Assert.Equal(3, n);
    }

    /// <summary>
    /// A candidate only the list search found is decided as a table candidate is, under the configured common-name numbers
    /// (identity-adjudication.md#direct-name-and-birth-match). Invented person: 阮彥澄, male, born 1980-05-20, Taiwanese on
    /// both sides, no document: 43.2 estimated namesakes.
    /// </summary>
    [Theory]
    [InlineData(null, IdentityDecision.Match, DirectNameBirthMatch.Reason)]
    // Common for the direct rule under 40; the match weight (25.39, above 23.61) does not conclude a pair the rule refused.
    [InlineData(40, IdentityDecision.ProbableMatch, DirectNameBirthMatch.CommonName)]
    public async Task A_candidate_found_only_by_the_list_search_is_decided_under_the_configured_name_frequency(int? limit, IdentityDecision decision, string code)
    {
        var ct = TestContext.Current.CancellationToken;
        await ImportAsync(("741", Profile("741", ["阮彥澄"], ["Yen-cheng|Juan"])));
        var service = new CaseService(_cases, TimeProvider.System, TestDates.Taipei, "test", new ProfileLineage(new ProfileExportReader(), _lists),
            nameFrequency: limit is { } l ? NameFrequencyPolicy.Default.With("TW", new NameFrequencySettings(5, l)) : null);
        var files = Case("阮彥澄", "JUAN YEN CHENG");
        var added = await CaseListSearch.FilesAsync(_listService, TxtCaseReader.ReadFiles(files).Subject, files.Keys, ct);
        var all = files.Concat(added).ToDictionary(f => f.Key, f => f.Value);
        var c = await service.CreateAsync($"s-name-birth-{limit}", new TriggerEventId("event"), TxtCaseReader.ReadFiles(all), ct, all);

        var a = await LatestAsync(c.CaseId);
        var hit = Assert.Single(a.Result.Hits);
        Assert.Equal(("DJ:741", 0, RetrievalMode.IndexSearch), (hit.Profile.ProfileKey.ToString(), hit.CandidateRows, Assert.Single(a.Result.Retrieved!).Mode));
        Assert.Equal(decision, hit.Identity.Decision);
        Assert.Contains(code, hit.Identity.ReasonCodes);
        Assert.DoesNotContain("FS_WEIGHT_MATCH", hit.Identity.ReasonCodes);
        Assert.Equal(25.39, Math.Round(hit.Identity.MatchWeight!.Total, 2));
        Assert.Equal(limit ?? 100, Assert.Single(a.Lineage!.NameFrequency!).MaxNamesakes);
    }
}
