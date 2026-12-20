using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

/// <summary>One captured version of a Profile's source text. Earlier versions are kept, never overwritten.</summary>
public sealed record ListProfileRecord(ProfileId ProfileId, int Version, string ContentHash, string SourceText, DateTimeOffset CapturedAt);

public sealed record ListContentVersion(ProfileId ProfileId, string ContentHash, int Version);

/// <summary>Holds no customer data.</summary>
public interface IListStore
{
    /// <summary>A new version only when the content hash differs from the current one.</summary>
    Task<(ListProfileRecord Current, bool Changed)> CaptureAsync(ProfileId profileId, string contentHash, string sourceText, DateTimeOffset now, CancellationToken ct);

    Task<IReadOnlyList<ListProfileRecord>> LatestAsync(CancellationToken ct);

    Task<IReadOnlyList<ListProfileRecord>> HistoryAsync(ProfileId profileId, CancellationToken ct);

    /// <summary>For each distinct content of these Profiles, the latest version that holds it; no source text is read.</summary>
    Task<IReadOnlyList<ListContentVersion>> ContentVersionsAsync(IReadOnlyCollection<ProfileId> profileIds, CancellationToken ct);

    /// <summary>Changes whenever a Profile version is captured (the list database is append-only).</summary>
    Task<long> VersionAsync(CancellationToken ct);
}
