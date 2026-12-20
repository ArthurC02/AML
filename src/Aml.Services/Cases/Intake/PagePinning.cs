using Aml.Contracts.Cases;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Services.Cases.Intake;

public sealed record UnusablePage(string PageId, string Status, string? Problem);

/// <summary>Named pages a Case cannot be given: unknown, REFUSED or FAILED ones, and those still PENDING.</summary>
public sealed record PagesRefused(IReadOnlyList<UnusablePage> Unusable, IReadOnlyList<string> NotReady) : IntakeRefusal;

public sealed record PinnedPages(IReadOnlyDictionary<string, string> Files, IReadOnlyList<UnusablePage> Unusable, IReadOnlyList<string> NotReady)
{
    public PagesRefused? Refused => Unusable.Count > 0 || NotReady.Count > 0 ? new(Unusable, NotReady) : null;

    public IReadOnlyDictionary<string, string> Join(IReadOnlyDictionary<string, string> files, IEnumerable<string>? pageIds)
    {
        var pages = pageIds?.Distinct(StringComparer.Ordinal).Select(PageId.Parse).Select(PageSnapshots.FileName)
            .Select(name => KeyValuePair.Create(name, Files[name])).ToList();
        return pages is not { Count: > 0 } ? files : files.Concat(pages).ToDictionary(f => f.Key, f => f.Value);
    }
}

public static class PagePinning
{
    private sealed record Pin(string? FileName = null, string? File = null, UnusablePage? Unusable = null, string? NotReady = null);

    public static async Task<PinnedPages> PinAsync(this IReceivedPages pages, IEnumerable<string> pageIds, CancellationToken ct)
    {
        var asked = pageIds.Select(text => text ?? "").Distinct(StringComparer.Ordinal).Select(text => (Text: text, Id: PageId.TryParse(text, out var id) ? id : (PageId?)null)).ToList();
        var read = await pages.SettleAsync(asked.Select(a => a.Id).OfType<PageId>(), TimeSpan.Zero, ct).ConfigureAwait(false);
        var pins = asked.Select(a => Of(a.Text, a.Id, read)).ToList();
        return new(pins.Where(p => p.FileName is not null).ToDictionary(p => p.FileName!, p => p.File!, StringComparer.Ordinal),
            [.. pins.Select(p => p.Unusable).OfType<UnusablePage>()], [.. pins.Select(p => p.NotReady).OfType<string>()]);
    }

    private static Pin Of(string text, PageId? id, Dictionary<PageId, PageRecord?> read) =>
        id is not { } pageId ? new(Unusable: new(text, ProblemCodes.NotFound, null))
        : !read.TryGetValue(pageId, out var page) ? new(NotReady: text)
        : page is null ? new(Unusable: new(text, ProblemCodes.NotFound, null))
        : page.Status == PageStatus.Read ? new(PageSnapshots.FileName(pageId), PageSnapshots.Write(page))
        : new(Unusable: new(text, EnumCodes.Code(page.Status), page.Problem));
}
