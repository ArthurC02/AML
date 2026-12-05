using Aml.Core.Cases;
using Aml.Core.CaseState;
using Aml.Core.Ports;
using Aml.Core.Screening;
using Aml.Infra.Html;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Infra.Persistence.Repositories;
using Aml.Infra.Txt;
using Aml.Services;
using Microsoft.Data.Sqlite;

namespace Aml.Tests.Integration;

/// <summary>Profile import: hashing across formats, queued re-analysis and the retrieval cache.</summary>
public sealed class ListImportTests : ServiceTestBase
{
    [Fact]
    public async Task A_changed_profile_queues_one_reanalysis_job_per_case_and_the_job_adds_a_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var c = await _caseService.CreateAsync("subject-11", "event-11", TxtCaseReader.ReadFiles(files), ct, files);

        var updated = files[ProfileName].Replace("Date of Birth\t1973", "Date of Birth\t1973/6/12", StringComparison.Ordinal);
        var report = await _listService.ImportAsync(new Dictionary<string, string> { [ProfileName] = updated }, ct);
        var job = Assert.Single(report.QueuedReanalyses);
        Assert.Equal((c.CaseId, "90000011", 1), (job.CaseId, job.ProfileId, job.Version));
        var item = Assert.Single(await _jobs.ListItemsAsync(report.BatchId!, ct));
        Assert.Equal(($"REANALYZE:{c.CaseId}:90000011:1", JobStatus.Pending), (item.IdempotencyKey, item.Status));
        Assert.Equal(1, (await _cases.GetAsync(c.CaseId, ct))!.CurrentRevision); // nothing runs inside the import

        var batch = Batch();
        Assert.Equal(1, await batch.RunOnceAsync(ct));
        Assert.Equal(2, (await _cases.GetAsync(c.CaseId, ct))!.CurrentRevision);
        Assert.Equal((JobStatus.Succeeded, 2), ((await _jobs.ListItemsAsync(report.BatchId!, ct))[0].Status, (await _jobs.ListItemsAsync(report.BatchId!, ct))[0].AnalysisRevision));
        Assert.Equal(updated, (await _cases.LatestInputAsync(c.CaseId, ct))![ProfileName]);

        // The same file again: unchanged, nothing queued.
        var again = await _listService.ImportAsync(new Dictionary<string, string> { [ProfileName] = updated }, ct);
        Assert.Equal((false, 0, null), (again.Profiles[0].Changed, again.QueuedReanalyses.Count, again.BatchId));
    }

    // The lineage's one query over a Case's Profiles: per Profile asked for, each distinct content with the latest version
    // holding it (a content that came back is its later version); a Profile not asked for is left out.
    [Fact]
    public async Task Content_versions_give_the_latest_version_of_each_content_of_several_profiles()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var (id, hash) in new[] { ("101", "ha"), ("101", "hb"), ("101", "ha"), ("102", "hc"), ("104", "hd") })
            await _lists.CaptureAsync(id, hash, "text " + hash, T0, _ => [], ct);

        var versions = await _lists.ContentVersionsAsync(["101", "102", "103"], ct);

        ListContentVersion[] expected = [new("101", "ha", 3), new("101", "hb", 2), new("102", "hc", 1)];
        Assert.Equal(expected, versions.OrderBy(v => v.ProfileId, StringComparer.Ordinal).ThenBy(v => v.ContentHash, StringComparer.Ordinal));
    }

    private const string ProfileTxt = "Profile_ID:\t123\nGender:\tMale\n";
    private const string ProfileHtml = "<html><body><table><tr><td>Profile_ID</td><td>123</td></tr><tr><td>Gender</td><td>Male</td></tr></table></body></html>";

    [Fact]
    public async Task Crlf_lf_bom_and_html_copies_of_one_profile_are_one_version()
    {
        var ct = TestContext.Current.CancellationToken;
        await _listService.ImportAsync(new Dictionary<string, string> { ["名單資料_123.txt"] = ProfileTxt }, ct);
        await _listService.ImportAsync(new Dictionary<string, string> { ["名單資料_123.txt"] = "﻿" + ProfileTxt.Replace("\n", "\r\n", StringComparison.Ordinal) }, ct);
        var html = await _listService.ImportAsync(new Dictionary<string, string> { ["名單資料_123.html"] = ProfileHtml }, ct);

        Assert.Equal((1, false), (html.Profiles[0].Version, html.Profiles[0].Changed));
        Assert.Single(await _listService.HistoryAsync("123", ct));
    }

    // A file the Profile reader cannot read (CaseInputException.IsUnreadable) is rejected; a reader that fails otherwise has a
    // bug, and the import fails instead of hiding it as a rejected file.
    [Fact]
    public async Task An_unreadable_profile_file_is_rejected_and_a_reader_fault_is_not_hidden_as_one()
    {
        var ct = TestContext.Current.CancellationToken;
        var unreadable = await _listService.ImportAsync(new Dictionary<string, string> { ["名單資料_123.txt"] = "Gender:\tMale\n" }, ct);
        Assert.Equal(["名單資料_123.txt"], unreadable.Rejected);
        Assert.Empty(unreadable.Profiles);

        var faulty = new ListService(_lists, _cases, _caseService, _ => throw new NotSupportedException("reader bug"), CaseInputException.IsUnreadable,
            TxtCaseReader.ReadFiles, TimeProvider.System);
        await Assert.ThrowsAsync<NotSupportedException>(() => faulty.ImportAsync(new Dictionary<string, string> { ["名單資料_123.txt"] = ProfileTxt }, ct));
    }

    [Fact]
    public async Task A_profile_id_mismatch_or_two_formats_in_one_import_is_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var mismatch = await _listService.ImportAsync(new Dictionary<string, string> { ["名單資料_999.txt"] = ProfileTxt }, ct);
        Assert.Equal(["名單資料_999.txt"], mismatch.Rejected);

        var twoFormats = await _listService.ImportAsync(new Dictionary<string, string> { ["名單資料_123.txt"] = ProfileTxt, ["名單資料_123.html"] = ProfileHtml }, ct);
        Assert.Equal(2, twoFormats.Rejected.Count);
        Assert.Empty(twoFormats.Profiles);
        Assert.Empty(await _listService.HistoryAsync("123", ct));
    }

    [Fact]
    public async Task Reanalysis_replaces_the_profile_by_id_whatever_its_file_name()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var html = files[ProfileName];
        files.Remove(ProfileName);
        files["名單資料_90000011.TXT"] = html; // same Profile under another spelling of the name
        var c = await _caseService.CreateAsync("subject-11", "event-11", TxtCaseReader.ReadFiles(files), ct, files);

        var updated = html.Replace("Date of Birth\t1973", "Date of Birth\t1973/6/12", StringComparison.Ordinal);
        var report = await _listService.ImportAsync(new Dictionary<string, string> { [ProfileName] = updated }, ct);
        Assert.Single(report.QueuedReanalyses);
        var after = await _listService.ReanalyzeWithLatestProfilesAsync(c.CaseId, ct);

        Assert.Equal(2, after.CurrentRevision);
        var input = (await _cases.LatestInputAsync(c.CaseId, ct))!;
        Assert.Equal(updated, input[ProfileName]);
        Assert.DoesNotContain("名單資料_90000011.TXT", input.Keys);
    }

    // A queued re-analysis read input I1; before it writes, POST …/analyses stores revision 2 with corrected customer files I2.
    // The re-analysis must not write revision 3 from I1: it is abandoned, and its next run builds on I2 with the new Profile.
    [Fact]
    public async Task A_reanalysis_overtaken_by_newer_input_is_not_written_and_its_rerun_builds_on_that_input()
    {
        var ct = TestContext.Current.CancellationToken;
        var (c, i2, updated, _) = await CaseWithQueuedProfileChangeAsync(ct);

        await Assert.ThrowsAsync<CaseInputSupersededException>(() => _listService.ReanalyzeWithLatestProfilesAsync(c.CaseId, ct,
            beforeWrite: () => _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(i2), ct, i2)));
        Assert.Equal(2, (await _cases.GetAsync(c.CaseId, ct))!.CurrentRevision);

        var after = await _listService.ReanalyzeWithLatestProfilesAsync(c.CaseId, ct);
        var input = (await _cases.LatestInputAsync(c.CaseId, ct))!;
        Assert.Equal((3, i2[CustomerFile], updated), (after.CurrentRevision, input[CustomerFile], input[ProfileName]));
    }

    // Revision 2 (customer files I2) is written between the job's read of the Case and its read of the latest input. Reading
    // the Case first makes that revision take the job's number, so nothing is written; read the other way round, the job
    // would read I1, then revision 2, and write revision 3 from I1 over I2.
    [Fact]
    public async Task A_revision_written_between_the_jobs_two_reads_never_yields_a_revision_from_older_input()
    {
        var ct = TestContext.Current.CancellationToken;
        var (c, i2, updated, _) = await CaseWithQueuedProfileChangeAsync(ct);
        var lists = ListServiceOn(new RevisionBetweenTheReads(_cases, () => _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(i2), ct, i2)));

        await Assert.ThrowsAsync<CaseInputSupersededException>(() => lists.ReanalyzeWithLatestProfilesAsync(c.CaseId, ct));
        Assert.Equal(2, (await _cases.GetAsync(c.CaseId, ct))!.CurrentRevision);

        var after = await lists.ReanalyzeWithLatestProfilesAsync(c.CaseId, ct);
        var input = (await _cases.LatestInputAsync(c.CaseId, ct))!;
        Assert.Equal((3, i2[CustomerFile], updated), (after.CurrentRevision, input[CustomerFile], input[ProfileName]));
    }

    // On its last attempt a superseded REANALYZE_CASE is deferred with the attempt given back, not dead-lettered; its next
    // run completes on the newest input.
    [Fact]
    public async Task A_superseded_reanalysis_on_its_last_attempt_is_deferred_and_later_completes_on_the_newest_input()
    {
        var ct = TestContext.Current.CancellationToken;
        var (c, i2, updated, batchId) = await CaseWithQueuedProfileChangeAsync(ct);
        var lists = ListServiceOn(new RevisionBetweenTheReads(_cases, () => _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(i2), ct, i2)));
        var batch = new BatchService(_jobs, _caseService, TxtCaseReader.ReadFiles, new BatchOptions { MaxAttempts = 1, RetryDelay = TimeSpan.Zero },
            TimeProvider.System, lists);

        Assert.Equal(1, await batch.RunOnceAsync(ct));
        var deferred = Assert.Single(await _jobs.ListItemsAsync(batchId, ct));
        Assert.Equal((JobStatus.Pending, BatchService.InputSuperseded, 0, (int?)null),
            (deferred.Status, deferred.ErrorCode, deferred.AttemptCount, deferred.AnalysisRevision));

        Assert.Equal(1, await batch.RunOnceAsync(ct));
        var done = Assert.Single(await _jobs.ListItemsAsync(batchId, ct));
        var input = (await _cases.LatestInputAsync(c.CaseId, ct))!;
        Assert.Equal((JobStatus.Succeeded, 1, (int?)3, i2[CustomerFile], updated),
            (done.Status, done.AttemptCount, done.AnalysisRevision, input[CustomerFile], input[ProfileName]));
    }

    // Revision 1 on customer files I1; a list import of a changed Profile queues its re-analysis. I2 corrects a customer file.
    private async Task<(CaseRecord Case, Dictionary<string, string> I2, string UpdatedProfile, string BatchId)> CaseWithQueuedProfileChangeAsync(CancellationToken ct)
    {
        var i1 = CaseFiles();
        var c = await _caseService.CreateAsync("subject-11", "event-11", TxtCaseReader.ReadFiles(i1), ct, i1);
        var updated = i1[ProfileName].Replace("Date of Birth\t1973", "Date of Birth\t1973/6/12", StringComparison.Ordinal);
        var report = await _listService.ImportAsync(new Dictionary<string, string> { [ProfileName] = updated }, ct);
        Assert.Single(report.QueuedReanalyses);
        return (c, new Dictionary<string, string>(i1) { [CustomerFile] = i1[CustomerFile] + "\n" }, updated, report.BatchId!);
    }

    private ListService ListServiceOn(ICaseStore store) =>
        new(_lists, store, _caseService, TxtCaseReader.ParseProfile, CaseInputException.IsUnreadable, TxtCaseReader.ReadFiles, TimeProvider.System, TxtCaseReader.ProfileExportText);

    /// <summary>
    /// The Case store, writing a revision once right after the first read of the Case or of its latest input, whichever
    /// comes first: so the revision lands between the re-analysis's two reads in either order.
    /// </summary>
    private sealed class RevisionBetweenTheReads(ICaseStore inner, Func<Task> writeOnce) : ICaseStore
    {
        private Func<Task>? _pending = writeOnce;

        public async Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(string caseId, CancellationToken ct) =>
            await AfterFirstRead(await inner.LatestInputAsync(caseId, ct));

        public async Task<CaseRecord?> GetAsync(string caseId, CancellationToken ct) => await AfterFirstRead(await inner.GetAsync(caseId, ct));

        private async Task<T> AfterFirstRead<T>(T read)
        {
            if (Interlocked.Exchange(ref _pending, null) is { } write) await write();
            return read;
        }

        public Task<CaseRecord> CreateAsync(CaseRecord record, CancellationToken ct) => inner.CreateAsync(record, ct);
        public Task<bool> AcceptAnalysisAsync(AnalysisRecord analysis, CaseStatus status, IReadOnlyDictionary<string, string>? files, CancellationToken ct) =>
            inner.AcceptAnalysisAsync(analysis, status, files, ct);
        public Task<AnalysisRecord?> GetAnalysisAsync(string caseId, int revision, CancellationToken ct) => inner.GetAnalysisAsync(caseId, revision, ct);
        public Task<IReadOnlyList<RevisionLine>> RevisionsAsync(string caseId, CancellationToken ct) => inner.RevisionsAsync(caseId, ct);
        public Task<IReadOnlyList<CaseRecord>> SearchAsync(string? subjectRef, string? triggerEventId, (DateTimeOffset At, string Id)? after, int limit, CancellationToken ct) =>
            inner.SearchAsync(subjectRef, triggerEventId, after, limit, ct);
        public Task<IReadOnlyList<(string CaseId, IReadOnlyDictionary<string, string> Files)>> LatestInputsAsync(CancellationToken ct) => inner.LatestInputsAsync(ct);
    }

    private const string CustomerFile = "客戶-聯絡資料.txt";

    [Fact]
    public async Task Direct_reference_accepts_the_dj_prefix_and_the_index_follows_new_captures()
    {
        var ct = TestContext.Current.CancellationToken;
        var profile = CaseFiles()[ProfileName];
        await _listService.ImportAsync(new Dictionary<string, string> { [ProfileName] = profile }, ct);

        var direct = (await _listService.GetProfileAsync("DJ:90000011", null, ct))!;
        Assert.Equal(("90000011", "DJ:90000011", 1, 1), (direct.ProfileId, direct.ProfileKey, direct.Version, direct.LatestVersion));
        Assert.Null(await _listService.GetProfileAsync("90000011", 2, ct));

        Assert.Empty(await _listService.SearchAsync("WANG Wei", 10, ct));
        await _listService.ImportAsync(new Dictionary<string, string> { ["名單資料_123.txt"] = "Profile_ID:\t123\n主要名稱:\n1\tWei\tWANG\n" }, ct);
        var search = await _listService.SearchAsync("WANG Wei", 10, ct);
        Assert.Contains(search, s => (s.ProfileKey, s.ProfileId) == ("DJ:123", "123"));
    }

    [Fact]
    public async Task An_import_compares_with_the_latest_input_of_a_case_not_an_earlier_one()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = CaseFiles();
        var original = files[ProfileName];
        var c = await _caseService.CreateAsync("subject-11", "event-11", TxtCaseReader.ReadFiles(files), ct, files);
        files[ProfileName] = original.Replace("Date of Birth\t1973", "Date of Birth\t1973/6/12", StringComparison.Ordinal);
        await _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(files), ct, files);

        // The imported content equals revision 1's Profile but differs from revision 2's, the latest.
        var report = await _listService.ImportAsync(new Dictionary<string, string> { [ProfileName] = original }, ct);

        var job = Assert.Single(report.QueuedReanalyses);
        Assert.Equal((c.CaseId, "90000011", 1), (job.CaseId, job.ProfileId, job.Version));
        var batch = Batch();
        Assert.Equal(1, await batch.RunOnceAsync(ct));
        Assert.Equal(3, (await _cases.GetAsync(c.CaseId, ct))!.CurrentRevision);
        Assert.Equal(original, (await _cases.LatestInputAsync(c.CaseId, ct))![ProfileName]);
    }
}
