using System.Collections.Frozen;
using System.ComponentModel;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;

namespace Aml.Services.PartiesAndLists;

public sealed record ProfileImport(ProfileId ProfileId, ProfileKey ProfileKey, int Version, bool Changed);

public sealed record ProfileView(ProfileId ProfileId, ProfileKey ProfileKey, int Version, int LatestVersion, string ContentHash, DateTimeOffset CapturedAt, SourceProfile Profile);

public sealed record ProfileSummary(
    [property: Description("名單編號（不含 DJ: 前綴）")] ProfileId ProfileId,
    [property: Description("名單鍵（DJ:<名單編號>）")] ProfileKey ProfileKey,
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
    [property: Description("官方名單有多列時，第一列以外的各列")] IReadOnlyList<OfficialListEntry>? FurtherOfficialLists,
    [property: Description("資料品質 finding")] IReadOnlyList<Finding> Findings,
    [property: Description("完整 Profile 的連結（view=full）")] string Full)
{
    public static ProfileSummary Of(ProfileView v) => new(v.ProfileId, v.ProfileKey, v.Version, v.LatestVersion, v.ContentHash, v.CapturedAt,
        v.Profile.RecordType, v.Profile.Gender, v.Profile.Names, v.Profile.Citizenship, v.Profile.Categories, v.Profile.Keywords,
        v.Profile.Roles, v.Profile.OfficialList, v.Profile.FurtherOfficialLists, v.Profile.Findings, $"{BusinessApi.Root}/profiles/{v.ProfileId}?version={v.Version}&view=full");
}

public sealed record SubjectSearch(ListSearchSnapshot Snapshot, IReadOnlyDictionary<ProfileId, string> Texts);

public sealed record ImportReport(IReadOnlyList<ProfileImport> Profiles, IReadOnlyList<string> Rejected,
    [property: Description("不是 UTF-8、改以 CP950（Big5）讀取的檔名，請檢查內容是否為亂碼")] IReadOnlyList<string> EncodingFallback);

public sealed class ListService(IListStore lists, IProfileExports exports, TimeProvider clock)
{
    private sealed record CachedIndex(long Version, ProfileIndex Index, FrozenDictionary<ProfileId, string> Texts);

    private CachedIndex? _index;

    public async Task<ImportReport> ImportAsync(IReadOnlyDictionary<string, string> files, CancellationToken ct, IReadOnlyList<string>? encodingFallback = null)
    {
        var (accepted, rejected) = SplitImportable(files);
        var imported = new List<ProfileImport>();
        foreach (var (id, content) in accepted)
        {
            var (current, changed) = await lists.CaptureAsync(new(id, Hash(content), content), clock.GetUtcNow(), ct).ConfigureAwait(false);
            imported.Add(new ProfileImport(current.ProfileId, ProfileKey.Of(current.ProfileId), current.Version, changed));
        }
        return new ImportReport(imported, rejected, encodingFallback ?? []);
    }

    private (List<(ProfileId Id, string Content)> Accepted, List<string> Rejected) SplitImportable(IReadOnlyDictionary<string, string> files)
    {
        var byImportable = files.GroupBy(f => ProfileFiles.IdOf(f.Key)).ToLookup(IsOneFileDescribingItsProfile);
        return ([.. byImportable[true].Select(g => (g.Key!, g.First().Value))], [.. byImportable[false].SelectMany(g => g.Select(f => f.Key))]);
    }

    private bool IsOneFileDescribingItsProfile(IGrouping<ProfileId?, KeyValuePair<string, string>> filesOfOneProfile) =>
        filesOfOneProfile.Key is { } profileId && filesOfOneProfile.Count() == 1 && Describes(profileId, filesOfOneProfile.First().Value);

    public async Task<IReadOnlyList<ListProfileRecord>> HistoryAsync(ProfileId profileId, CancellationToken ct) =>
        await lists.HistoryAsync(profileId, ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<RetrievedCandidate>> SearchAsync(string name, int top, CancellationToken ct) =>
        (await IndexForCurrentListVersionAsync(ct).ConfigureAwait(false)).Index.Search(name, top);

    public async Task<SubjectSearch> SearchAsync(ScreenedSubject subject, IReadOnlyCollection<PartyIdentification> searchIdentifications, CancellationToken ct)
    {
        var (version, index, texts) = await IndexForCurrentListVersionAsync(ct).ConfigureAwait(false);
        var candidates = ListSearch.Candidates(index, subject, searchIdentifications);
        var evaluated = new Dictionary<ProfileId, string>();
        foreach (var id in candidates.Take(ProfileIndex.MaxCandidates).Select(c => c.ProfileId).Where(texts.ContainsKey))
            evaluated[id] = texts[id];
        return new SubjectSearch(ListSearch.Of(version, candidates), evaluated);
    }

    public async Task<ProfileView?> GetProfileAsync(ProfileId profileId, int? version, CancellationToken ct)
    {
        var history = await lists.HistoryAsync(profileId, ct).ConfigureAwait(false);
        if (history.Count == 0) return null;
        var r = version is { } v ? history.FirstOrDefault(h => h.Version == v) : history[^1];
        return r is null ? null : new ProfileView(r.ProfileId, ProfileKey.Of(r.ProfileId), r.Version, history[^1].Version, r.ContentHash, r.CapturedAt, exports.Read(r.SourceText));
    }

    public async Task<MergeResult> MergesAsync(CancellationToken ct) =>
        ProfileMerge.Resolve(ParseInListOrder(await lists.LatestAsync(ct).ConfigureAwait(false)));

    private async Task<CachedIndex> IndexForCurrentListVersionAsync(CancellationToken ct)
    {
        CachedIndex? index = null;
        for (var attempt = 0; attempt < SnapshotAttempts && index is null; attempt++)
            index = await IndexOfOneVersionAsync(ct).ConfigureAwait(false);
        return index ?? throw new ListChangingException($"The list database changed during each of {SnapshotAttempts} reads; retry the request.");
    }

    private async Task<CachedIndex?> IndexOfOneVersionAsync(CancellationToken ct)
    {
        var version = await lists.VersionAsync(ct).ConfigureAwait(false);
        if (_index is { } cached && cached.Version == version) return cached;
        var records = await lists.LatestAsync(ct).ConfigureAwait(false);
        if (await lists.VersionAsync(ct).ConfigureAwait(false) != version) return null;
        var index = new CachedIndex(version, new ProfileIndex(ParseInListOrder(records)),
            records.ToFrozenDictionary(r => r.ProfileId, r => r.SourceText));
        _index = index;
        return index;
    }

    private const int SnapshotAttempts = 3;

    private List<SourceProfile> ParseInListOrder(IReadOnlyList<ListProfileRecord> records)
    {
        try
        {
            return records.AsParallel().AsOrdered().Select(r => exports.Read(r.SourceText)).ToList();
        }
        catch (AggregateException)
        {
            return records.Select(r => exports.Read(r.SourceText)).ToList();
        }
    }

    private bool Describes(ProfileId profileId, string content)
    {
        try
        {
            return exports.Read(content).ProfileKey == ProfileKey.Of(profileId);
        }
        catch (Exception e) when (exports.IsUnreadable(e))
        {
            return false;
        }
    }

    private string Hash(string content) => ProfileFiles.Hash(content, exports);
}

public sealed class ListChangingException : Exception
{
    public ListChangingException(string message) : base(message) { }
}
