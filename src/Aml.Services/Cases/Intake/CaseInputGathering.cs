using System.Text;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Pages;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.PartiesAndLists;
using Aml.Services.Ports;

namespace Aml.Services.Cases.Intake;

public sealed record CaseUpload(Func<CancellationToken, Task<IReadOnlyDictionary<string, byte[]>?>> ReadFiles, IReadOnlyCollection<string> PageIds, bool SearchList,
    PageUrls Urls);

public sealed record GatheredInput(CaseInput Input, IReadOnlyDictionary<string, string> Files);

public sealed class CaseInputGathering(IReceivedPages pages, ListService lists, CasePagesService casePages, ICaseInputFiles caseFiles)
{
    private sealed record Gathered(BatchItemRequest Item, CaseInput? Input);

    public async Task<IntakeOutcome<GatheredInput, PagesRefused>> GatherAsync(BatchItemRequest item, PageUrls urls, CancellationToken ct) =>
        await (await GatherAsync([item], [urls], oneCase: true, ct).ConfigureAwait(false))
            .ThenAsync(g => Task.FromResult(new GatheredInput(g[0].Input ?? caseFiles.Read(g[0].Item.Files), g[0].Item.Files))).ConfigureAwait(false);

    public async Task<IntakeOutcome<IReadOnlyList<BatchItemRequest>, PagesRefused>> GatherAsync(IReadOnlyList<BatchItemRequest> items, IReadOnlyList<PageUrls> urls, CancellationToken ct) =>
        await (await GatherAsync(items, urls, oneCase: false, ct).ConfigureAwait(false))
            .ThenAsync(g => Task.FromResult<IReadOnlyList<BatchItemRequest>>([.. g.Select(x => x.Item)])).ConfigureAwait(false);

    public async Task<IntakeOutcome<GatheredInput, IntakeRefusal>> GatherAsync(CaseUpload upload, CancellationToken ct)
    {
        var pinned = await PinAsync(upload.PageIds, ct).ConfigureAwait(false);
        if (pinned.Refused is { } refused) return new IntakeOutcome<GatheredInput, IntakeRefusal>.Refused(refused);
        if (await upload.ReadFiles(ct).ConfigureAwait(false) is not { } uploaded) return new IntakeOutcome<GatheredInput, IntakeRefusal>.Refused(new UploadRefused());
        var bytes = new Dictionary<string, byte[]>(uploaded, StringComparer.OrdinalIgnoreCase);
        PutTexts(bytes, pinned.Files);
        var input = caseFiles.Read(bytes);
        if (upload.SearchList)
        {
            caseFiles.RequireFilesOfTableRows(input, bytes.Keys);
            PutTexts(bytes, await CaseListSearch.FilesAsync(lists, input.Subject, bytes.Keys, ct).ConfigureAwait(false));
            input = caseFiles.Read(bytes);
        }
        var received = (await casePages.ReceiveAsync([upload.Urls], ct).ConfigureAwait(false))[0];
        if (received.Count > 0)
        {
            PutTexts(bytes, received);
            input = caseFiles.Read(bytes);
        }
        return new IntakeOutcome<GatheredInput, IntakeRefusal>.Taken(new(input, bytes.ToDictionary(b => b.Key, b => caseFiles.Text(b.Value))));
    }

    private async Task<IntakeOutcome<List<Gathered>, PagesRefused>> GatherAsync(IReadOnlyList<BatchItemRequest> items, IReadOnlyList<PageUrls> urls, bool oneCase, CancellationToken ct)
    {
        var pinned = await PinAsync([.. items.SelectMany(i => i.PageIds ?? [])], ct).ConfigureAwait(false);
        if (pinned.Refused is { } refused) return new IntakeOutcome<List<Gathered>, PagesRefused>.Refused(refused);
        List<BatchItemRequest> joined = [.. items.Select(i => i with { Files = pinned.Join(i.Files, i.PageIds), PageUrls = null })];
        var searched = new List<Gathered>();
        foreach (var item in joined) searched.Add(await SearchedAsync(item, oneCase, ct).ConfigureAwait(false));
        var received = await casePages.ReceiveAsync(urls, ct).ConfigureAwait(false);
        return new IntakeOutcome<List<Gathered>, PagesRefused>.Taken([.. searched.Select((g, n) => received[n].Count == 0 ? g
            : new Gathered(g.Item with { Files = WithPages(g.Item.Files, received[n]) }, null))]);
    }

    private async Task<PinnedPages> PinAsync(IReadOnlyCollection<string> pageIds, CancellationToken ct) =>
        pageIds.Count == 0 ? new PinnedPages(new Dictionary<string, string>(), [], []) : await pages.PinAsync(pageIds, ct).ConfigureAwait(false);

    private async Task<Gathered> SearchedAsync(BatchItemRequest item, bool oneCase, CancellationToken ct)
    {
        var input = oneCase ? caseFiles.Read(item.Files) : item.SearchList ? ReadOrNull(item.Files) : null;
        if (!item.SearchList || input is null) return new(item, input);
        caseFiles.RequireFilesOfTableRows(input, item.Files.Keys);
        var added = await CaseListSearch.FilesAsync(lists, input.Subject, item.Files.Keys, ct).ConfigureAwait(false);
        var all = item.Files.Concat(added.Where(a => !item.Files.ContainsKey(a.Key))).ToDictionary(f => f.Key, f => f.Value);
        return new(item with { Files = all }, caseFiles.Read(all));
    }

    private CaseInput? ReadOrNull(IReadOnlyDictionary<string, string> files)
    {
        try
        {
            return caseFiles.Read(files);
        }
        catch (CaseInputException)
        {
            return null;
        }
    }

    private static void PutTexts(Dictionary<string, byte[]> bytes, IReadOnlyDictionary<string, string> texts)
    {
        foreach (var (name, text) in texts) bytes[name] = Encoding.UTF8.GetBytes(text);
    }

    private static Dictionary<string, string> WithPages(IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, string> pages)
    {
        var all = new Dictionary<string, string>(files);
        foreach (var (name, text) in pages) all[name] = text;
        return all;
    }
}
