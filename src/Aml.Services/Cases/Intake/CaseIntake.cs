using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Ports;

namespace Aml.Services.Cases.Intake;

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: the check of the files, the Case and its jobs, what they read as, and the workflow it may go on with")]
public sealed class CaseIntake(ICaseInputFiles caseFiles, ICaseStore cases, IJobStore jobs, StoredCases stored, CaseWorkflow workflow, TimeProvider clock)
{
    public async Task<CaseSummary> CreateAsync(NewCase asked, CaseUpload sent, CancellationToken ct)
    {
        Check(sent);
        var held = await cases.CreateAsync(CaseRecord.Opened(asked, clock.GetUtcNow()), new CaseAnalysisRequest(asked.CaseId, sent).Job(), ct).ConfigureAwait(false);
        return (await stored.GetSummaryAsync(held.CaseId, ct).ConfigureAwait(false))!;
    }

    public async Task<CaseSummary?> ReanalyzeAsync(CaseId caseId, CaseUpload sent, CancellationToken ct)
    {
        if (await cases.GetAsync(caseId, ct).ConfigureAwait(false) is null) return null;
        Check(sent);
        await jobs.EnqueueAsync(new CaseAnalysisRequest(caseId, sent).Job(), clock.GetUtcNow(), ct).ConfigureAwait(false);
        return await stored.GetSummaryAsync(caseId, ct).ConfigureAwait(false);
    }

    private void Check(CaseUpload sent)
    {
        var input = caseFiles.Read(sent.Files);
        if (sent.SearchList) caseFiles.RequireFilesOfTableRows(input, sent.Files.Keys);
    }

    public async Task<(CaseSummary Summary, bool Queued)?> ResumeAsync(CaseId caseId, CancellationToken ct)
    {
        if (await cases.GetStandingAsync(caseId, ct).ConfigureAwait(false) is not { } standing) return null;
        var queued = await MayGoOnAsync(standing, ct).ConfigureAwait(false)
            && await jobs.ResumeAsync(new CaseAnalysisRequest(caseId, Sent: null).Job(), clock.GetUtcNow(), ct).ConfigureAwait(false);
        return ((await stored.GetSummaryAsync(caseId, ct).ConfigureAwait(false))!, queued);
    }

    private async Task<bool> MayGoOnAsync(CaseStanding standing, CancellationToken ct)
    {
        if (standing.HasOpenWork || standing.Failed is not null) return !standing.HasOpenWork;
        var latest = await cases.GetAnalysisAsync(standing.Case.CaseId, standing.Case.CurrentRevision, ct).ConfigureAwait(false);
        return latest is not null && workflow.MayGoOnFrom(latest, clock.GetUtcNow());
    }
}
