using Aml.Contracts;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;

namespace Aml.Services;

public sealed record UnusablePage(string PageId, string Status, string? Problem);

public sealed record PinnedPages(IReadOnlyDictionary<string, string> Files, IReadOnlyList<UnusablePage> Unusable, IReadOnlyList<string> NotReady)
{
    public IReadOnlyDictionary<string, string> Join(IReadOnlyDictionary<string, string> files, IEnumerable<string>? pageIds)
    {
        var pages = pageIds?.Distinct(StringComparer.Ordinal).Select(PageSnapshots.FileName)
            .Select(name => KeyValuePair.Create(name, Files[name])).ToList();
        return pages is not { Count: > 0 } ? files : files.Concat(pages).ToDictionary(f => f.Key, f => f.Value);
    }
}

public static class PagePinning
{
    private const string NotFound = "NOT_FOUND";

    public static async Task<PinnedPages> PinAsync(this IReceivedPages pages, IEnumerable<string> pageIds, CancellationToken ct)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var unusable = new List<UnusablePage>();
        var notReady = new List<string>();
        // Read with no wait: an id not yielded is still PENDING. A read that fails throws and pins nothing.
        var ids = pageIds.Distinct(StringComparer.Ordinal).ToList();
        var read = new Dictionary<string, PageRecord?>(StringComparer.Ordinal);
        await foreach (var settled in pages.GetAllAsync(ids, TimeSpan.Zero, ct).ConfigureAwait(false)) read[settled.PageId] = settled.Page;
        foreach (var id in ids)
            switch (read.TryGetValue(id, out var stored) ? stored : null)
            {
                case null when !read.ContainsKey(id): notReady.Add(id); break;
                case null: unusable.Add(new(id, NotFound, null)); break;
                case { Status: PageStatus.Read } page: files[PageSnapshots.FileName(id)] = PageSnapshots.Write(page); break;
                case var page: unusable.Add(new(id, EnumCodes.Code(page.Status), page.Problem)); break;
            }
        return new(files, unusable, notReady);
    }
}
