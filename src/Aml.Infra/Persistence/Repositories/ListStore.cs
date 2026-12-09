using Aml.Services.Ports;
using Dapper;

namespace Aml.Infra.Persistence.Repositories;

public sealed class ListStore(SqliteDatabase db) : IListStore
{
    private sealed record Row(string ProfileId, long Version, string ContentHash, string SourceText, string CapturedAt);

    public Task<(ListProfileRecord Current, bool Changed)> CaptureAsync(string profileId, string contentHash, string sourceText, DateTimeOffset now, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            var current = await c.QuerySingleOrDefaultAsync<Row>(new CommandDefinition(db.Sql["Extraction.GetLatestProfile"], new { profileId }, tx, cancellationToken: ct)).ConfigureAwait(false);
            if (current?.ContentHash == contentHash) return (Map(current), false);

            var version = (int)(current?.Version ?? 0) + 1;
            await c.ExecuteAsync(new CommandDefinition(db.Sql["Extraction.InsertProfile"],
                new { profileId, version, contentHash, sourceText, now = SqliteValues.FormatTime(now) }, tx, cancellationToken: ct)).ConfigureAwait(false);
            return (new ListProfileRecord(profileId, version, contentHash, sourceText, now), true);
        }, ct);

    public async Task<IReadOnlyList<ListProfileRecord>> LatestAsync(CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        return (await c.QueryAsync<Row>(new CommandDefinition(db.Sql["Extraction.LatestProfiles"], cancellationToken: ct)).ConfigureAwait(false)).Select(Map).ToList();
    }

    public async Task<IReadOnlyList<ListProfileRecord>> HistoryAsync(string profileId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        return (await c.QueryAsync<Row>(new CommandDefinition(db.Sql["Extraction.ProfileHistory"], new { profileId }, cancellationToken: ct)).ConfigureAwait(false)).Select(Map).ToList();
    }

    public async Task<IReadOnlyList<ListContentVersion>> ContentVersionsAsync(IReadOnlyCollection<string> profileIds, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var rows = await c.QueryAsync<(string ProfileId, string ContentHash, long Version)>(
            new CommandDefinition(db.Sql["Extraction.ProfileContentVersions"], new { profileIds }, cancellationToken: ct)).ConfigureAwait(false);
        return rows.Select(r => new ListContentVersion(r.ProfileId, r.ContentHash, (int)r.Version)).ToList();
    }

    public async Task<long> VersionAsync(CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        return await c.ExecuteScalarAsync<long>(new CommandDefinition(db.Sql["Extraction.ListVersion"], cancellationToken: ct)).ConfigureAwait(false);
    }

    private static ListProfileRecord Map(Row r) => new(r.ProfileId, (int)r.Version, r.ContentHash, r.SourceText, SqliteValues.ParseTime(r.CapturedAt));
}
