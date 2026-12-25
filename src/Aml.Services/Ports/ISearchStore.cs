using Aml.Core.Search;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public sealed record WrittenFile(string Name, string Sha256);

public sealed record SearchWriteIntent(int BasisRevision, IReadOnlyList<WrittenFile> Files);

public interface ISearchStore
{
    Task QueueAsync(SearchRun run, NewJob job, CancellationToken ct);

    Task<SearchRun?> GetAsync(SearchId searchId, CancellationToken ct);

    Task<SearchRun?> LatestAsync(CaseId caseId, CancellationToken ct);

    Task<bool> SaveAsync(SearchRun run, string leaseOwner, CancellationToken ct);

    Task<bool> SaveIntentAsync(SearchId searchId, SearchWriteIntent intent, string leaseOwner, CancellationToken ct);

    Task<SearchWriteIntent?> GetIntentAsync(SearchId searchId, CancellationToken ct);
}
