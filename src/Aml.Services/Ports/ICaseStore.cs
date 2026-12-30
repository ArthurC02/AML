using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface ICaseStore
{
    Task<CaseRecord> CreateAsync(CaseRecord record, NewJob analysis, CancellationToken ct);

    Task<CaseRecord?> GetAsync(CaseId caseId, CancellationToken ct);

    Task<CaseStanding?> GetStandingAsync(CaseId caseId, CancellationToken ct);

    Task<bool> AcceptAnalysisAsync(CaseRecord accepted, AnalysisRecord analysis, RevisionInput input, CancellationToken ct);

    Task<AnalysisRecord?> GetAnalysisAsync(CaseId caseId, int revision, CancellationToken ct);

    Task<IReadOnlyList<RevisionLine>> RevisionsAsync(CaseId caseId, NumberedPage page, CancellationToken ct);

    Task<IReadOnlyList<CaseRecord>> SearchAsync(CaseQuery query, PageAsked page, CancellationToken ct);

    Task<IReadOnlyList<(long Number, CaseChange Change)>> FinishesAsync(long after, int limit, CancellationToken ct);

    Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(CaseId caseId, CancellationToken ct);
}

internal static class StoredCase
{
    extension(ICaseStore cases)
    {
        public async Task<CaseRecord> StoredAsync(CaseId caseId, CancellationToken ct) =>
            await cases.GetAsync(caseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {caseId} is not stored");

        public async Task<IReadOnlyDictionary<string, string>> StoredInputAsync(CaseId caseId, CancellationToken ct) =>
            await cases.LatestInputAsync(caseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {caseId} has no stored input");
    }
}

public sealed record RevisionInput(IReadOnlyDictionary<string, string> Files, NewJob? Next = null, JobLease? Ends = null);

public sealed record CaseQuery(string? SubjectRef, TriggerEventId? TriggerEventId);
