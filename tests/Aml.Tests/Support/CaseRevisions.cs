using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel;
using Aml.Services.Ports;

namespace Aml.Tests;

internal static class CaseRevisions
{
    public static readonly CaseAnalysis Complete = new([], [], []);
    public static readonly CaseAnalysis Incomplete = new([], [ProfileKey.Of("DJ:9")], []);

    private static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);

    public static CaseRecord Opened(string caseId, string trigger = "e") => CaseRecord.Opened(new(new(caseId), "s", new(trigger)), T0);

    public static CaseRecord After(params CaseAnalysis[] analyses) => analyses.Aggregate(Opened("c1"), (c, analysis) => c.Accept(c.Next(analysis)));

    public static AnalysisRecord Next(this CaseRecord basis, CaseAnalysis analysis) =>
        First(analysis, new([], null)) with { CaseId = basis.CaseId, Revision = basis.NextRevision(), CreatedAt = T0.AddMinutes(basis.NextRevision()) };

    public static AnalysisRecord First(CaseAnalysis analysis, CaseExplanation explanation) => new(new("c1"), 1, analysis, explanation,
        new AnalysisLineage([], [], "policy", "codes", StoredFormat.Version, "app", new DateOnly(2026, 12, 1), [], "weights", "score"),
        new AnalysisQuality(0, 0, 0, 0, 0, 0, new Dictionary<string, int>()), T0);

    public static Task<bool> AcceptAsync(this ICaseStore store, CaseRecord basis, AnalysisRecord analysis, CancellationToken ct, IReadOnlyDictionary<string, string>? files = null) =>
        store.AcceptAnalysisAsync(basis.Accept(analysis), analysis, new(files ?? new Dictionary<string, string>()), ct);
}
