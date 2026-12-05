using System.Collections.Frozen;
using System.ComponentModel;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.CaseState;
using Aml.Core.Identity;
using Aml.Core.Ports;
using Aml.Core.Retrieval;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Services;

public sealed record ProfileImport(string ProfileId, string ProfileKey, int Version, bool Changed);

public sealed record ProfileView(string ProfileId, string ProfileKey, int Version, int LatestVersion, string ContentHash, DateTimeOffset CapturedAt, SourceProfile Profile);

/// <summary>No identifier values and, of personal data, only names (docs/decisions.md#business-api-data-and-workbook); the whole Profile is at the full link.</summary>
public sealed record ProfileSummary(
    [property: Description("名單編號（不含 DJ: 前綴）")] string ProfileId,
    [property: Description("名單鍵（DJ:<名單編號>）")] string ProfileKey,
    [property: Description("此版本")] int Version,
    [property: Description("最新版本")] int LatestVersion,
    [property: Description("內容 SHA-256")] string ContentHash,
    [property: Description("擷取時間")] DateTimeOffset CapturedAt,
    [property: Description("記錄類型：Person 或組織、船舶等")] string RecordType,
    [property: Description("性別")] Gender? Gender,
    [property: Description("姓名與別名")][property: Sensitivity(Sensitivity.Personal)] IReadOnlyList<string> Names,
    [property: Description("國籍（ISO 3166-1 alpha-2）")] IReadOnlyList<string> Citizenship,
    [property: Description("名單類別")] IReadOnlyList<SourceCategory> Categories,
    [property: Description("關鍵字")] IReadOnlyList<string> Keywords,
    [property: Description("職務")] IReadOnlyList<ProfileRole> Roles,
    [property: Description("官方名單記錄")] OfficialListEntry? OfficialList,
    [property: Description("資料品質 finding")] IReadOnlyList<string> Findings,
    [property: Description("完整 Profile 的連結（view=full）")] string Full)
{
    public static ProfileSummary Of(ProfileView v) => new(v.ProfileId, v.ProfileKey, v.Version, v.LatestVersion, v.ContentHash, v.CapturedAt,
        v.Profile.RecordType, v.Profile.Gender, v.Profile.Names, v.Profile.Citizenship, v.Profile.Categories, v.Profile.Keywords,
        v.Profile.Roles, v.Profile.OfficialList, v.Profile.Findings, $"/api/profiles/{v.ProfileId}?version={v.Version}&view=full");
}

public enum CandidateSource { CaseTable, LatestInputProfileFiles, ListSearch }

public sealed record ReanalysisJob(string JobId, string CaseId, string ProfileId, string ProfileKey, int Version);

public sealed record ImportReport(IReadOnlyList<ProfileImport> Profiles, string? BatchId, IReadOnlyList<ReanalysisJob> QueuedReanalyses, IReadOnlyList<string> Rejected);

/// <summary>
/// List database and retrieval (operating architecture steps 3 and 5); customer data stays in the Cases. A changed Profile's
/// new version and the REANALYZE_CASE jobs of the Cases that used it are written in one transaction; history is never overwritten.
/// </summary>
/// <param name="unreadable">Whether what <paramref name="parseProfile"/> threw says the content is no readable Profile (an import
/// rejects that file); anything else it throws is a fault and is not caught.</param>
public sealed class ListService(
    IListStore lists, ICaseStore caseStore, CaseService cases,
    Func<string, SourceProfile> parseProfile, UnreadableInput unreadable, Func<IReadOnlyDictionary<string, string>, CaseInput> readCase, TimeProvider clock,
    ProfileExportText? exportText = null)
{
    // ponytail: the texts of the whole list are kept with the index so a search pins the version it searched; a store
    // read of one version's texts by id is the upgrade when list volumes make this too large.
    private sealed record CachedIndex(long Version, ProfileIndex Index, FrozenDictionary<string, string> Texts);

    private CachedIndex? _index;

    public async Task<ImportReport> ImportAsync(IReadOnlyDictionary<string, string> files, CancellationToken ct)
    {
        var imported = new List<ProfileImport>();
        var (accepted, rejected) = SplitImportable(files);
        if (accepted.Count == 0) return new ImportReport(imported, null, [], rejected);

        // ponytail: Cases created between this read and the capture are not queued; they carry their own Profile files.
        var inputs = await caseStore.LatestInputsAsync(ct).ConfigureAwait(false);
        var used = HashCaseFilesOnceByProfile(inputs, accepted.Select(a => a.Id).ToHashSet(StringComparer.Ordinal));
        var batchId = Guid.CreateVersion7().ToString();
        var queued = new List<ReanalysisJob>();
        foreach (var (id, content) in accepted)
        {
            var capture = await CaptureProfileAsync(id, content, used, batchId, ct).ConfigureAwait(false);
            imported.Add(capture.Profile);
            queued.AddRange(capture.Queued);
        }
        return new ImportReport(imported, queued.Count > 0 ? batchId : null, queued, rejected);
    }

    private async Task<(ProfileImport Profile, IReadOnlyList<ReanalysisJob> Queued)> CaptureProfileAsync(
        string id, string content, ILookup<string, (string CaseId, string Hash)> used, string batchId, CancellationToken ct)
    {
        var hash = Hash(content);
        var affected = used[id].Where(f => f.Hash != hash).Select(f => f.CaseId).Distinct().ToList();
        List<ReanalysisJob> planned = [];
        var (current, changed, jobIds) = await lists.CaptureAsync(id, hash, content, clock.GetUtcNow(), version =>
        {
            planned = affected.Select(caseId => new ReanalysisJob(Guid.CreateVersion7().ToString(), caseId, id, ProfileKeys.KeyOf(id), version)).ToList();
            return planned.Select(j => new NewJob(j.JobId, BatchService.ReanalyzeCase, batchId,
                $"REANALYZE:{j.CaseId}:{id}:{version}", JsonSerializer.Serialize(j, CaseJson.Options))).ToList();
        }, ct).ConfigureAwait(false);
        var imported = new ProfileImport(current.ProfileId, ProfileKeys.KeyOf(current.ProfileId), current.Version, changed);
        return (imported, planned.Where(j => jobIds.Contains(j.JobId)).ToList());
    }

    private (List<(string Id, string Content)> Accepted, List<string> Rejected) SplitImportable(IReadOnlyDictionary<string, string> files)
    {
        var accepted = new List<(string Id, string Content)>();
        var rejected = new List<string>();
        foreach (var group in files.GroupBy(f => ProfileFiles.IdOf(f.Key)))
            if (IsOneFileDescribingItsProfile(group)) accepted.Add((group.Key!, group.First().Value));
            else rejected.AddRange(group.Select(f => f.Key));
        return (accepted, rejected);
    }

    private bool IsOneFileDescribingItsProfile(IGrouping<string?, KeyValuePair<string, string>> filesOfOneProfile) =>
        filesOfOneProfile.Key is { } profileId && filesOfOneProfile.Count() == 1 && Describes(profileId, filesOfOneProfile.First().Value);

    private ILookup<string, (string CaseId, string Hash)> HashCaseFilesOnceByProfile(
        IEnumerable<(string CaseId, IReadOnlyDictionary<string, string> Files)> inputs, HashSet<string> profileIds) =>
        inputs.SelectMany(i => i.Files.Select(f => (i.CaseId, ProfileId: ProfileFiles.IdOf(f.Key), f.Value)))
            .Where(f => f.ProfileId is not null && profileIds.Contains(f.ProfileId))
            .ToLookup(f => f.ProfileId!, f => (f.CaseId, Hash: Hash(f.Value)), StringComparer.Ordinal);

    /// <summary>
    /// Re-analyzes the Case's latest stored input with its Profiles at their current list versions. The Case is read before
    /// its input, so a revision written after that read may carry newer input: then nothing is written and
    /// <see cref="CaseInputSupersededException"/> is thrown, and the job runs again on the new latest input.
    /// </summary>
    public async Task<CaseRecord> ReanalyzeWithLatestProfilesAsync(string caseId, CancellationToken ct, Func<Task>? beforeWrite = null, bool writeIfStageAnswerMissing = true)
    {
        var basis = await caseStore.GetAsync(caseId, ct).ConfigureAwait(false) ?? throw new KeyNotFoundException($"Case {caseId} not found");
        var input = await caseStore.LatestInputAsync(caseId, ct).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Case {caseId} has no stored input");
        var updated = new Dictionary<string, string>(input);
        foreach (var id in input.Keys.Select(ProfileFiles.IdOf).OfType<string>().Distinct())
            if (await lists.GetAsync(id, ct).ConfigureAwait(false) is { } latest && FilesOf(input, id).Any(f => Hash(f.Value) != latest.ContentHash))
                ReplaceEveryFileOfProfileWithListVersion(updated, input, id, latest.SourceText);
        var inputAlreadyMatchesListDatabase = updated.Count == input.Count && updated.All(f => input.TryGetValue(f.Key, out var v) && v == f.Value);
        if (inputAlreadyMatchesListDatabase) return basis;
        return await cases.ReanalyzeOnAsync(basis, readCase(updated), ct, updated, beforeWrite, writeIfStageAnswerMissing).ConfigureAwait(false);
    }

    private static void ReplaceEveryFileOfProfileWithListVersion(Dictionary<string, string> updated, IReadOnlyDictionary<string, string> input, string profileId, string listVersion)
    {
        foreach (var f in FilesOf(input, profileId)) updated.Remove(f.Key);
        updated[ProfileFiles.FileName(profileId)] = listVersion;
    }

    public async Task<IReadOnlyList<ListProfileRecord>> HistoryAsync(string profileId, CancellationToken ct) =>
        await lists.HistoryAsync(ProfileKeys.IdOf(profileId), ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<RetrievedCandidate>> SearchAsync(string name, int top, CancellationToken ct) =>
        (await IndexForCurrentListVersionAsync(ct).ConfigureAwait(false)).Index.Search(name, top);

    /// <summary>
    /// The files a Case asking for the list search adds to its input (identity-adjudication.md#retrieval-modes): the snapshot
    /// of the candidates the current list database gives for the subject (<see cref="ListSearch"/>), and the latest stored
    /// text of each evaluated candidate whose Profile file the caller did not send (a file the caller sent wins). Searched
    /// in process over the local list database; nothing leaves.
    /// </summary>
    /// <remarks>The version stamped, the index searched and every text pinned come from one list version (<see cref="CachedIndex"/>).</remarks>
    public async Task<IReadOnlyDictionary<string, string>> SearchFilesAsync(ScreenedSubject subject, IEnumerable<string> sentFileNames, CancellationToken ct)
    {
        var (version, index, texts) = await IndexForCurrentListVersionAsync(ct).ConfigureAwait(false);
        var candidates = index.Candidates(subject.Names, IdentityDecisionPolicy.SearchDocuments(subject));
        var sent = sentFileNames.Select(ProfileFiles.IdOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var files = new Dictionary<string, string>(StringComparer.Ordinal) { [ListSearch.FileName] = ListSearch.Write(ListSearch.Of(version, candidates)) };
        foreach (var c in candidates.Take(ListSearch.MaxCandidates).Where(c => !sent.Contains(c.ProfileId)))
            if (texts.TryGetValue(c.ProfileId, out var text))
                files[ProfileFiles.FileName(c.ProfileId)] = text;
        return files;
    }

    public async Task<ProfileView?> GetProfileAsync(string profileId, int? version, CancellationToken ct)
    {
        var history = await lists.HistoryAsync(ProfileKeys.IdOf(profileId), ct).ConfigureAwait(false);
        var r = version is { } v ? history.FirstOrDefault(h => h.Version == v) : history.Count > 0 ? history[^1] : null;
        return r is null ? null : new ProfileView(r.ProfileId, ProfileKeys.KeyOf(r.ProfileId), r.Version, history[^1].Version, r.ContentHash, r.CapturedAt, parseProfile(r.SourceText));
    }

    public async Task<IReadOnlyList<RetrievedCandidate>?> CaseCandidatesAsync(string caseId, CandidateSource source, int top, CancellationToken ct)
    {
        var input = await caseStore.LatestInputAsync(caseId, ct).ConfigureAwait(false);
        if (input is null) return null;
        var all = source switch
        {
            CandidateSource.LatestInputProfileFiles => input.Keys.Select(ProfileFiles.IdOf).OfType<string>().Distinct()
                .Select(p => new RetrievedCandidate(p, ProfileKeys.KeyOf(p), "", "PREVIOUS_CASE_INPUT", 1, RetrievalMode.PreviousLink)).ToList(),
            CandidateSource.ListSearch => (readCase(input).Retrieved?.Candidates ?? [])
                .Select(c => new RetrievedCandidate(c.ProfileId, c.ProfileKey, c.MatchedName, c.Route, 1, c.Mode)).ToList(),
            _ => readCase(input).Rows.GroupBy(r => r.ProfileId)
                .Select(g => new RetrievedCandidate(g.Key, ProfileKeys.KeyOf(g.Key), g.First().MatchedName, "CASE_TABLE", 1, RetrievalMode.ControlledSet)).ToList(),
        };
        return all.Take(top).Select(c => c with { Truncated = all.Count > top }).ToList();
    }

    public async Task<MergeResult> MergesAsync(CancellationToken ct) =>
        ProfileMerge.Resolve(ParseInListOrder(await lists.LatestAsync(ct).ConfigureAwait(false)));

    /// <summary>
    /// The index of one list version with that version's Profile texts. The version is read before and after the Profiles:
    /// a capture in between means the Profiles may be of a later version, so they are read again, never cached under the
    /// earlier label. A list still changing after <see cref="SnapshotAttempts"/> reads fails with <see cref="ListChangingException"/>.
    /// </summary>
    private async Task<CachedIndex> IndexForCurrentListVersionAsync(CancellationToken ct)
    {
        for (var attempt = 0; attempt < SnapshotAttempts; attempt++)
        {
            var version = await lists.VersionAsync(ct).ConfigureAwait(false);
            if (_index is { } cached && cached.Version == version) return cached;
            var records = await lists.LatestAsync(ct).ConfigureAwait(false);
            if (await lists.VersionAsync(ct).ConfigureAwait(false) != version) continue;
            var index = new CachedIndex(version, new ProfileIndex(ParseInListOrder(records)),
                records.ToFrozenDictionary(r => r.ProfileId, r => r.SourceText, StringComparer.Ordinal));
            _index = index;
            return index;
        }
        throw new ListChangingException($"The list database changed during each of {SnapshotAttempts} reads; retry the request.");
    }

    // ponytail: three reads of a quiet list is a judgement call; an import storm longer than that fails the request (retry later).
    private const int SnapshotAttempts = 3;

    // Parsing is a pure function of the stored text, so the list parses in parallel. On a failure it parses again in order,
    // so the first failing record surfaces as itself, the same one every time.
    private List<SourceProfile> ParseInListOrder(IReadOnlyList<ListProfileRecord> records)
    {
        try
        {
            return records.AsParallel().AsOrdered().Select(r => parseProfile(r.SourceText)).ToList();
        }
        catch (AggregateException)
        {
            return records.Select(r => parseProfile(r.SourceText)).ToList();
        }
    }

    private static IEnumerable<KeyValuePair<string, string>> FilesOf(IReadOnlyDictionary<string, string> files, string profileId) =>
        files.Where(f => ProfileFiles.IdOf(f.Key) == profileId);

    // Content the Profile reader cannot read is rejected; a fault of the reader is not hidden as a rejected file.
    private bool Describes(string profileId, string content)
    {
        try
        {
            return parseProfile(content).ProfileKey == ProfileKeys.KeyOf(profileId);
        }
        catch (Exception e) when (unreadable(e))
        {
            return false;
        }
    }

    private string Hash(string content) => ProfileFiles.Hash(content, exportText);
}

/// <summary>The list database kept changing while it was read, so no consistent version could be searched; retry later.</summary>
public sealed class ListChangingException : Exception
{
    public ListChangingException() : base("The list database kept changing while it was read.") { }

    public ListChangingException(string message) : base(message) { }

    public ListChangingException(string message, Exception inner) : base(message, inner) { }
}
