using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PartiesAndLists.Profiles;

public sealed record NewsItem(string? ItemId, string Title, string? Publisher, PartialDate? PublishedOn, string Text,
    string? Url = null, string? RetrievedOn = null, PartialDate? UpdatedOn = null, DocumentId? Page = null)
{
    public string SourceId(ProfileKey profileKey, int index)
    {
        if (!string.IsNullOrWhiteSpace(ItemId)) return ItemId;
        return index == 0 ? $"{profileKey}#news" : $"{profileKey}#news-{index + 1}";
    }

    public static string NotesSourceId(ProfileKey profileKey) => $"{profileKey}#notes";
}
