using Aml.Core.PublicTextReading.Pages;

namespace Aml.Core.Cases;

/// <summary>A Case's pageUrls, taken only whole; a list that breaks the rules names what it breaks, never a URL.</summary>
public sealed record PageUrls(IReadOnlyList<string> Canonical, IReadOnlyList<BrokenPageUrl> Broken, bool TooMany)
{
    /// <summary>So a Case's job reads all its pages in one wait.</summary>
    public const int Max = IReceivedPages.MaxWaitedPageIds;

    public static readonly PageUrls None = new([], [], false);

    public bool Taken => !TooMany && Broken.Count == 0;

    public static PageUrls Read(IReadOnlyList<string?>? urls)
    {
        if (urls is not { Count: > 0 }) return None;
        if (urls.Count > Max) return new([], [], true);
        var read = urls.Select(PageUrl.Read).ToList();
        return new([.. read.Where(r => r.Canonical is not null).Select(r => r.Canonical!)],
            [.. read.Select((r, i) => (r.Broken, i)).Where(x => x.Broken is not null).Select(x => new BrokenPageUrl(x.i, x.Broken!))], false);
    }
}

public sealed record BrokenPageUrl(int Index, string Rule);
