using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Services.Ports;

namespace Aml.Tests;

internal static class CaseRevisions
{
    public static readonly CaseAnalysis Complete = new([], [], []);
    public static readonly CaseAnalysis Incomplete = new([], [ProfileKey.Of("DJ:9")], []);

    private static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);

    public static CaseRecord Opened(string caseId, string trigger = "e") => CaseRecord.Opened(new(caseId), ("s", new(trigger)), T0);

    public static CaseRecord After(params CaseAnalysis[] analyses) => analyses.Aggregate(Opened("c1"), (c, analysis) => c.Accept(c.Next(analysis)));

    public static AnalysisRecord Next(this CaseRecord basis, CaseAnalysis analysis) =>
        new(basis.CaseId, basis.NextRevision(), analysis.CaseResult(), analysis, null, null, null, T0.AddMinutes(basis.NextRevision()));

    public static Task<bool> AcceptAsync(this ICaseStore store, CaseRecord basis, AnalysisRecord analysis, CancellationToken ct, IReadOnlyDictionary<string, string>? files = null) =>
        store.AcceptAnalysisAsync(basis.Accept(analysis), analysis, files, ct);
}
