using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Identifiers;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

/// <summary>
/// A pair's texts, read once for every rule. <see cref="ReadNews"/> is the one place in Identity that reads an attached
/// item's text (checked by the build, AML0014); every rule compares the readings.
/// </summary>
internal sealed record PairTexts(IReadOnlyList<NewsStated> News, IReadOnlyList<IReadOnlyList<NewsIdentifier>> Stated, NotesEvents.Reading? Notes)
{
    internal static PairTexts Read(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf = null, List<string>? findings = null) =>
        Of(ReadNews(p, news), PairNotes.ReadNotes(s, p, asOf), asOf, findings);

    internal static PairTexts Of(IReadOnlyList<NewsStated> news, NotesEvents.Reading? notes = null, DateOnly? asOf = null, List<string>? findings = null) =>
        new(news, NewsStatedCheck.Stated(news, asOf, findings), notes);

    internal static IReadOnlyList<NewsStated> ReadNews(SourceProfile p, IReadOnlyList<NewsItem> news) =>
        [.. news.Select(n => NewsStated.Read(n.Text, p.Names))];
}
