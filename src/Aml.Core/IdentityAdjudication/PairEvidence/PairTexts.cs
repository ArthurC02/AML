using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Identifiers;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal sealed record PairTexts(IReadOnlyList<NewsStated> News, IReadOnlyList<IReadOnlyList<NewsIdentifier>> Stated, NotesEvents.Reading? Notes)
{
    internal static PairTexts Of(IReadOnlyList<NewsStated> news, NotesEvents.Reading? notes = null, DateOnly? asOf = null, List<string>? findings = null) =>
        new(news, NewsStatedCheck.Stated(news, asOf, findings), notes);

    internal static IReadOnlyList<NewsStated> ReadNews(SourceProfile p, IReadOnlyList<NewsItem> news) =>
        [.. news.Select(n => NewsStated.Read(n.Text, p.Names))];
}
