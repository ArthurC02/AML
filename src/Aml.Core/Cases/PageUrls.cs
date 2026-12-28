using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases;

public sealed record PageUrls(IReadOnlyList<string> Canonical, IReadOnlyList<BrokenPageUrl> Broken, bool TooMany)
{
    public const int Max = IPublicDocuments.MaxWaitedDocumentIds;

    public static readonly PageUrls None = new([], [], false);

    public IReadOnlyList<DocumentId> NotAnswered { get; init; } = [];

    public bool Taken => !TooMany && Broken.Count == 0;

    public IReadOnlyList<RequestedDocument> AskedAt(DateTimeOffset now) =>
        [.. Canonical.Select(url => new RequestedDocument(DocumentId.Of(url), DocumentStatus.Pending, AskedAt: now, Url: url))
            .Concat(NotAnswered.Select(id => new RequestedDocument(id, DocumentStatus.Pending, AskedAt: now))).DistinctBy(document => document.DocumentId)];

    public PageUrls With(IReadOnlyList<string> profileNewsUrls) => this with { Canonical = [.. Canonical.Union(profileNewsUrls, StringComparer.Ordinal)] };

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
