using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Persistence;
using Aml.Services.Ports;

namespace Aml.Infra.PartiesAndLists.Persistence;

public sealed class ListStore(SqliteDatabase db) : IListStore
{
    private sealed record Row(string ProfileId, long Version, string ContentHash, string SourceText, string CapturedAt);

    public Task<(ListProfileRecord Current, bool Changed)> CaptureAsync(ListProfileContent profile, DateTimeOffset now, CancellationToken ct) =>
        db.WriteAsync(async tx =>
        {
            var (profileId, contentHash, sourceText) = profile;
            var current = (await tx.AllAsync<Row>(db.Sql["List.GetProfile"], new { profileId = profileId.Value, version = (int?)null }, ct).ConfigureAwait(false)).SingleOrDefault();
            if (current?.ContentHash == contentHash) return (Map(current), false);

            var version = (int)(current?.Version ?? 0) + 1;
            await tx.ExecuteAsync(db.Sql["List.InsertProfile"], new { profileId = profileId.Value, version, contentHash, sourceText, now = SqliteValues.FormatTime(now) }, ct).ConfigureAwait(false);
            return (new ListProfileRecord(profileId, version, contentHash, sourceText, now), true);
        }, ct);

    public async Task<IReadOnlyList<ListProfileRecord>> LatestAsync(CancellationToken ct) =>
        (await db.AllAsync<Row>("List.LatestProfiles", null, ct).ConfigureAwait(false)).ConvertAll(Map);

    public async Task<ListProfileRecord?> GetAsync(ProfileId profileId, int? version, CancellationToken ct) =>
        await db.OneAsync<Row>("List.GetProfile", new { profileId = profileId.Value, version }, ct).ConfigureAwait(false) is { } row ? Map(row) : null;

    public async Task<IReadOnlyList<ListProfileVersion>> VersionsAsync(ProfileId profileId, NumberedPage page, CancellationToken ct) =>
        (await db.AllAsync<(long Version, string ContentHash, string CapturedAt)>("List.ProfileVersions", new { profileId = profileId.Value, after = page.After, limit = page.Size }, ct).ConfigureAwait(false))
            .ConvertAll(r => new ListProfileVersion((int)r.Version, r.ContentHash, SqliteValues.ParseTime(r.CapturedAt)));

    public async Task<IReadOnlyList<ListContentVersion>> ContentVersionsAsync(IReadOnlyCollection<ProfileId> profileIds, CancellationToken ct) =>
        (await db.AllAsync<(string ProfileId, string ContentHash, long Version)>("List.ProfileContentVersions", new { profileIds = profileIds.Select(p => p.Value).ToList() }, ct).ConfigureAwait(false))
            .ConvertAll(r => new ListContentVersion(new(r.ProfileId), r.ContentHash, (int)r.Version));

    public Task<long> VersionAsync(CancellationToken ct) => db.OneAsync<long>("List.ListVersion", null, ct);

    private static ListProfileRecord Map(Row r) => new(new(r.ProfileId), (int)r.Version, r.ContentHash, r.SourceText, SqliteValues.ParseTime(r.CapturedAt));
}
