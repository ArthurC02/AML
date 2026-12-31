using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PartiesAndLists.Profiles;

public sealed record NewsItem(string? ItemId, string Title, string? Publisher, PartialDate? PublishedOn, string Text,
    string? Url = null, string? RetrievedOn = null, PartialDate? UpdatedOn = null, DocumentId? Page = null)
{
    internal string Written { get; private init; } = Text;

    public NewsItem ForReading() => this with { Text = TextFolding.ForReading(Text), Written = Text };

    public string SourceId(ProfileKey profileKey, int index)
    {
        if (!string.IsNullOrWhiteSpace(ItemId)) return ItemId;
        return index == 0 ? $"{profileKey}#news" : $"{profileKey}#news-{index + 1}";
    }

    public static string NotesSourceId(ProfileKey profileKey) => $"{profileKey}#notes";
}
