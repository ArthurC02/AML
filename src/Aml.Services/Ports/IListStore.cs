using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public sealed record ListProfileRecord(ProfileId ProfileId, int Version, string ContentHash, string SourceText, DateTimeOffset CapturedAt);

public sealed record ListContentVersion(ProfileId ProfileId, string ContentHash, int Version);

public sealed record ListProfileVersion(int Version, string ContentHash, DateTimeOffset CapturedAt);

public sealed record ListProfileContent(ProfileId ProfileId, string ContentHash, string SourceText);

public interface IListStore
{
    Task<(ListProfileRecord Current, bool Changed)> CaptureAsync(ListProfileContent profile, DateTimeOffset now, CancellationToken ct);

    Task<IReadOnlyList<ListProfileRecord>> LatestAsync(CancellationToken ct);

    Task<ListProfileRecord?> GetAsync(ProfileId profileId, int? version, CancellationToken ct);

    Task<IReadOnlyList<ListProfileVersion>> VersionsAsync(ProfileId profileId, NumberedPage page, CancellationToken ct);

    Task<IReadOnlyList<ListContentVersion>> ContentVersionsAsync(IReadOnlyCollection<ProfileId> profileIds, CancellationToken ct);

    Task<long> VersionAsync(CancellationToken ct);
}
