using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Integration.Cases;

public abstract class LookedUpCaseTestBase : ServiceTestBase
{
    private protected readonly LookupJobs _lookups;

    private protected readonly ManualTimeProvider _clock = new(T0);

    protected LookedUpCaseTestBase() => _lookups = new(_db, _cases, _caseService, _clock);

    protected static readonly DocumentRecord First = LookupJobs.Judgment("TPDM,115,金訴,1,20260615,1", $"被告{LookupJobs.Name}犯詐欺取財罪，處有期徒刑一年。");
    protected static readonly DocumentRecord Second = LookupJobs.Judgment("TPDM,115,金訴,2,20260715,1", $"被告{LookupJobs.Name}涉嫌洗錢，遭起訴。");

    protected async Task<CaseId> CaseAsync(string? taxId = null)
    {
        var files = ListSearchFiles.Case(taxId is null ? LookupJobs.Name : "大明實業股份有限公司", "Chang Wen-hua", taxId: taxId);
        return (await _caseService.CreateAsync("s-lookup", new TriggerEventId("e-lookup"), TxtCaseReader.ReadFiles(files), Ct, files)).CaseId;
    }

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected async Task<IReadOnlyList<string>> JudgmentFilesAsync(CaseId caseId) =>
        [.. (await _cases.LatestInputAsync(caseId, Ct))!.Keys.Where(DocumentSnapshots.IsJudgment).Order(StringComparer.Ordinal)];
}
