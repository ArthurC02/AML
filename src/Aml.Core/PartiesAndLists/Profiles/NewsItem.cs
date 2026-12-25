using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PartiesAndLists.Profiles;

public sealed record NewsItem(ProfileId ProfileId, string? DocumentId, string Title, string? Publisher, PartialDate? PublishedOn, string Text,
    string? Url = null, string? RetrievedOn = null, PartialDate? UpdatedOn = null)
{
    public string SourceId(ProfileKey profileKey, int index) =>
        !string.IsNullOrWhiteSpace(DocumentId) ? DocumentId : index == 0 ? $"{profileKey}#news" : $"{profileKey}#news-{index + 1}";

    public static string NotesSourceId(ProfileKey profileKey) => $"{profileKey}#notes";

    public static IReadOnlyList<string> SourceIds(ProfileKey profileKey, IReadOnlyList<NewsItem> news) => [.. news.Select((n, i) => n.SourceId(profileKey, i))];
}
