using System.Text;
using Aml.Contracts.Cases;
using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.PartiesAndLists;
using Aml.Services.Ports;

namespace Aml.Services.Cases.CaseJobs;

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: the Case's stored input, its pages, the lists, the files, and the day and the rules the list is read by")]
public sealed class CaseInputGathering(ICaseStore cases, CaseDocumentsService documents, ListService lists, ICaseInputFiles caseFiles, TimeProvider clock, TimeZoneInfo timeZone, IdentityRules rules)
{
    public Task<GatheredInput> GatherAsync(CaseAnalysisRequest request, CancellationToken ct) =>
        request.Sent is { } sent ? SentAsync(request.CaseId, sent, ct) : AskedAgainAsync(request.CaseId, ct);

    private async Task<GatheredInput> SentAsync(CaseId caseId, CaseUpload sent, CancellationToken ct)
    {
        var (files, input) = (sent.Files, caseFiles.Read(sent.Files));
        if (sent.SearchList) (files, input) = With(files, await CaseListSearch.FilesAsync(lists, input.Subject, files.Keys, ct).ConfigureAwait(false));
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), timeZone).DateTime);
        var pages = await documents.ReceiveAsync(caseId, (sent.PageUrls ?? []).Union(input.NewsUrlsToRead(today, rules), StringComparer.Ordinal), ct).ConfigureAwait(false);
        if (pages.Count > 0) (files, input) = With(files, pages);
        return new(input, caseFiles.Texts(files));
    }

    private (IReadOnlyDictionary<string, byte[]> Files, CaseInput Input) With(IReadOnlyDictionary<string, byte[]> files, IReadOnlyDictionary<string, string> added)
    {
        var all = new Dictionary<string, byte[]>(files, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, text) in added) all[name] = Encoding.UTF8.GetBytes(text);
        return (all, caseFiles.Read(all));
    }

    private async Task<GatheredInput> AskedAgainAsync(CaseId caseId, CancellationToken ct)
    {
        var held = await cases.LatestInputAsync(caseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {caseId} has no stored input");
        var files = new Dictionary<string, string>(held);
        if (CaseFiles.RequestedDocuments.In(held) is { } pages)
            files[CaseFiles.RequestedDocuments.FileName] = CaseFiles.RequestedDocuments.Write([.. pages.Select(page => page.AskedAgain(clock.GetUtcNow()))]);
        if (CaseFiles.JudgmentLookup.In(held)?.MayFindMore() == true) files.Remove(CaseFiles.JudgmentLookup.FileName);
        if (CaseFiles.LatestSearch.In(held)?.MayFindMore() == true) files.Remove(CaseFiles.LatestSearch.FileName);
        return new(caseFiles.Read(files), files);
    }
}
