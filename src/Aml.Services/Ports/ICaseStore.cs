using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface ICaseStore
{
    /// <summary>Inserts the Case; when (triggerEventId, subjectRef) already exists, returns the existing one.</summary>
    Task<CaseRecord> CreateAsync(CaseRecord record, CancellationToken ct);

    Task<CaseRecord?> GetAsync(CaseId caseId, CancellationToken ct);

    /// <summary>One transaction. False when the revision number is taken (nothing stored) or a newer one is current (this one stays as history).</summary>
    Task<bool> AcceptAnalysisAsync(AnalysisRecord analysis, CaseStatus status, IReadOnlyDictionary<string, string>? files, CancellationToken ct);

    Task<AnalysisRecord?> GetAnalysisAsync(CaseId caseId, int revision, CancellationToken ct);

    /// <summary>Oldest first; empty for an unknown Case.</summary>
    Task<IReadOnlyList<RevisionLine>> RevisionsAsync(CaseId caseId, CancellationToken ct);

    /// <summary>Ordered by (created at, id).</summary>
    Task<IReadOnlyList<CaseRecord>> SearchAsync(CaseQuery query, (DateTimeOffset At, string Id)? after, int limit, CancellationToken ct);

    Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(CaseId caseId, CancellationToken ct);
}

/// <summary>The Cases a caller asks for, by subject and trigger event; a null filter matches all.</summary>
public sealed record CaseQuery(string? SubjectRef, TriggerEventId? TriggerEventId);
