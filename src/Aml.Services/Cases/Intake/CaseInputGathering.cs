using System.Text;
using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.PartiesAndLists;
using Aml.Services.Ports;

namespace Aml.Services.Cases.Intake;

public sealed record SentFile(byte[] Bytes, string Text)
{
    public static SentFile Of(string text) => new(Encoding.UTF8.GetBytes(text), text);
}

public sealed record CaseUpload(IReadOnlyDictionary<string, SentFile> Files, IReadOnlyCollection<string> DocumentIds, bool SearchList, PageUrls Urls);

public sealed record GatheredCase(IReadOnlyDictionary<string, SentFile> Sent, CaseInput Input)
{
    public GatheredInput ToStore() => new(Input, Sent.ToDictionary(f => f.Key, f => f.Value.Text));
}

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: the documents, the lists, the files, and the day and the rules the list is read by")]
public sealed class CaseInputGathering(IPublicDocuments documents, ListService lists, ICaseInputFiles caseFiles, TimeProvider clock, TimeZoneInfo timeZone, IdentityRules rules)
{
    public async Task<(GatheredCase? Gathered, DocumentsRefused? Refused)> GatherAsync(CaseUpload upload, CancellationToken ct)
    {
        var (pinned, refused) = await documents.PinAsync(upload.DocumentIds, ct).ConfigureAwait(false);
        if (pinned is null) return (null, refused);
        var gathered = With(upload.Files, pinned);
        if (!upload.SearchList) return (gathered, null);
        caseFiles.RequireFilesOfTableRows(gathered.Input, gathered.Sent.Keys);
        var found = await CaseListSearch.FilesAsync(lists, gathered.Input.Subject, gathered.Sent.Keys, ct).ConfigureAwait(false);
        return (With(gathered.Sent, found), null);
    }

    public GatheredCase With(IReadOnlyDictionary<string, SentFile> sent, IReadOnlyDictionary<string, string> added)
    {
        var all = new Dictionary<string, SentFile>(sent, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, text) in added) all[name] = SentFile.Of(text);
        return new(all, caseFiles.Read(all.ToDictionary(f => f.Key, f => f.Value.Bytes)));
    }

    public async Task<BatchItemRequest> SearchedAsync(BatchItemRequest item, CancellationToken ct)
    {
        if (!item.SearchList || caseFiles.ReadOrNull(item.Files) is not { } input) return item;
        caseFiles.RequireFilesOfTableRows(input, item.Files.Keys);
        var found = await CaseListSearch.FilesAsync(lists, input.Subject, item.Files.Keys, ct).ConfigureAwait(false);
        var searched = item.With(found);
        _ = caseFiles.Read(searched.Files);
        return searched;
    }

    public IReadOnlyList<string> NewsUrlsToRead(BatchItemRequest item) => caseFiles.ReadOrNull(item.Files) is { } input ? NewsUrlsToRead(input) : [];

    public IReadOnlyList<string> NewsUrlsToRead(CaseInput input) =>
        input.NewsUrlsToRead(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), timeZone).DateTime), rules);
}
