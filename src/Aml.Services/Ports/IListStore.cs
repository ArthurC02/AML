namespace Aml.Services.Ports;

/// <summary>One captured version of a Profile's source text. Earlier versions are kept, never overwritten.</summary>
public sealed record ListProfileRecord(string ProfileId, int Version, string ContentHash, string SourceText, DateTimeOffset CapturedAt);

/// <summary>The latest version of a Profile whose content has this hash.</summary>
public sealed record ListContentVersion(string ProfileId, string ContentHash, int Version);

/// <summary>The list database of structured Profiles (operating architecture step 3). Holds no customer data.</summary>
public interface IListStore
{
    /// <summary>Stores a new version when the content hash differs from the current one. Returns the current record and whether it changed.</summary>
    Task<(ListProfileRecord Current, bool Changed)> CaptureAsync(string profileId, string contentHash, string sourceText, DateTimeOffset now, CancellationToken ct);

    Task<IReadOnlyList<ListProfileRecord>> LatestAsync(CancellationToken ct);

    Task<IReadOnlyList<ListProfileRecord>> HistoryAsync(string profileId, CancellationToken ct);

    /// <summary>For each distinct content of these Profiles, the latest version that holds it; no source text is read.</summary>
    Task<IReadOnlyList<ListContentVersion>> ContentVersionsAsync(IReadOnlyCollection<string> profileIds, CancellationToken ct);

    /// <summary>Changes whenever a Profile version is captured (the list database is append-only).</summary>
    Task<long> VersionAsync(CancellationToken ct);
}
