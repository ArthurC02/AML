using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Persistence;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Infra.PartiesAndLists.Persistence;

public sealed class ListStore(SqliteDatabase db) : IListStore
{
    private sealed record Row(string ProfileId, long Version, string ContentHash, string SourceText, string CapturedAt);

    public Task<(ListProfileRecord Current, bool Changed)> CaptureAsync(ListProfileContent profile, DateTimeOffset now, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            var (profileId, contentHash, sourceText) = profile;
            var current = await c.QuerySingleOrDefaultAsync<Row>(new CommandDefinition(db.Sql["List.GetLatestProfile"], new { profileId = profileId.Value }, tx, cancellationToken: ct)).ConfigureAwait(false);
            if (current?.ContentHash == contentHash) return (Map(current), false);

            var version = (int)(current?.Version ?? 0) + 1;
            await c.ExecuteAsync(new CommandDefinition(db.Sql["List.InsertProfile"],
                new { profileId = profileId.Value, version, contentHash, sourceText, now = SqliteValues.FormatTime(now) }, tx, cancellationToken: ct)).ConfigureAwait(false);
            return (new ListProfileRecord(profileId, version, contentHash, sourceText, now), true);
        }, ct);

    public async Task<IReadOnlyList<ListProfileRecord>> LatestAsync(CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        return (await c.QueryAsync<Row>(new CommandDefinition(db.Sql["List.LatestProfiles"], cancellationToken: ct)).ConfigureAwait(false)).Select(Map).ToList();
    }

    public async Task<IReadOnlyList<ListProfileRecord>> HistoryAsync(ProfileId profileId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        return (await c.QueryAsync<Row>(new CommandDefinition(db.Sql["List.ProfileHistory"], new { profileId = profileId.Value }, cancellationToken: ct)).ConfigureAwait(false)).Select(Map).ToList();
    }

    public async Task<IReadOnlyList<ListContentVersion>> ContentVersionsAsync(IReadOnlyCollection<ProfileId> profileIds, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var rows = await c.QueryAsync<(string ProfileId, string ContentHash, long Version)>(
            new CommandDefinition(db.Sql["List.ProfileContentVersions"], new { profileIds = profileIds.Select(p => p.Value).ToList() }, cancellationToken: ct)).ConfigureAwait(false);
        return rows.Select(r => new ListContentVersion(new(r.ProfileId), r.ContentHash, (int)r.Version)).ToList();
    }

    public async Task<long> VersionAsync(CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        return await c.ExecuteScalarAsync<long>(new CommandDefinition(db.Sql["List.ListVersion"], cancellationToken: ct)).ConfigureAwait(false);
    }

    private static ListProfileRecord Map(Row r) => new(new(r.ProfileId), (int)r.Version, r.ContentHash, r.SourceText, SqliteValues.ParseTime(r.CapturedAt));
}
