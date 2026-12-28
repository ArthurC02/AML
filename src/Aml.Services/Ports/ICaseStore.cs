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

    Task<IReadOnlyList<RevisionLine>> RevisionsAsync(CaseId caseId, CancellationToken ct);

    Task<IReadOnlyList<CaseRecord>> SearchAsync(CaseQuery query, PageAsked page, CancellationToken ct);

    Task<IReadOnlyList<(long Number, CaseChange Change)>> FinishesAsync(long after, int limit, CancellationToken ct);

    Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(CaseId caseId, CancellationToken ct);
}

public sealed record RevisionInput(IReadOnlyDictionary<string, string> Files, NewJob? Next = null, JobLease? Ends = null);

public sealed record CaseQuery(string? SubjectRef, TriggerEventId? TriggerEventId);
