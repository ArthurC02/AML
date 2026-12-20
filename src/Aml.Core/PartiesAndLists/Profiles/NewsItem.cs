using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PartiesAndLists.Profiles;

/// <param name="UpdatedOn">Shown, never a report date.</param>
public sealed record NewsItem(ProfileId ProfileId, string? DocumentId, string Title, string? Publisher, PartialDate? PublishedOn, string Text,
    string? Url = null, string? RetrievedOn = null, PartialDate? UpdatedOn = null)
{
    /// <summary>Never blank: the guard NegativesRestOnOneDocument treats a blank source as no source.</summary>
    public string SourceId(ProfileKey profileKey, int index) =>
        !string.IsNullOrWhiteSpace(DocumentId) ? DocumentId : index == 0 ? $"{profileKey}#news" : $"{profileKey}#news-{index + 1}";

    public static string NotesSourceId(ProfileKey profileKey) => $"{profileKey}#notes";

    public static IReadOnlyList<string> SourceIds(ProfileKey profileKey, IReadOnlyList<NewsItem> news) => [.. news.Select((n, i) => n.SourceId(profileKey, i))];
}
