using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Services.Cases;

namespace Aml.Tests;

internal static class CaseServiceCalls
{
    public static async Task<CaseRecord> CreateAsync(this CaseService service, string subjectRef, TriggerEventId triggerEventId, CaseInput input, CancellationToken ct,
        IReadOnlyDictionary<string, string>? files = null, RevisionWrite? write = null, CaseId? caseId = null) =>
        await service.CreateAsync(new(subjectRef, triggerEventId, caseId), Gathered(input, files), write ?? RevisionWrite.Unguarded, ct);

    public static Task<(CaseRecord Case, bool Inserted)> CreateOrGetAsync(this CaseService service, string subjectRef, TriggerEventId triggerEventId, CaseInput input, CancellationToken ct,
        IReadOnlyDictionary<string, string>? files = null) =>
        service.CreateOrGetAsync(new(subjectRef, triggerEventId), Gathered(input, files), RevisionWrite.Unguarded, ct);

    public static Task<CaseRecord?> ReanalyzeAsync(this CaseService service, CaseId caseId, CaseInput input, CancellationToken ct, IReadOnlyDictionary<string, string>? files = null) =>
        service.ReanalyzeAsync(caseId, Gathered(input, files), ct);

    private static GatheredInput Gathered(CaseInput input, IReadOnlyDictionary<string, string>? files) => new(input, files ?? new Dictionary<string, string>());
}
