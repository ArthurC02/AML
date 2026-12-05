using Aml.Core.PublicText;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

/// <summary>
/// What one pair reads from its texts, read once and handed to every rule that needs it: each attached item's stated
/// reading (<see cref="NewsStated"/>), what each states next to the Profile's names with the birth dates that are no real
/// date left out (<see cref="NewsStatedCheck.Stated"/>), and the Profile notes' time line (<see cref="HardConflictGate.ReadNotes"/>).
/// The one file of Identity that reads an attached item's text (<see cref="ReadNews"/>); every rule compares the readings.
/// </summary>
internal sealed record PairTexts(IReadOnlyList<NewsStated> News, IReadOnlyList<IReadOnlyList<NewsIdentifier>> Stated, NotesEvents.Reading? Notes)
{
    internal static PairTexts Read(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf = null, List<string>? findings = null) =>
        Of(ReadNews(p, news), HardConflictGate.ReadNotes(s, p, asOf), asOf, findings);

    /// <summary>The pair's texts from readings made elsewhere: the notes are read only by a caller that has the subject.</summary>
    internal static PairTexts Of(IReadOnlyList<NewsStated> news, NotesEvents.Reading? notes = null, DateOnly? asOf = null, List<string>? findings = null) =>
        new(news, NewsStatedCheck.Stated(news, asOf, findings), notes);

    /// <summary>The adapter: each item's stated reading from its text and the Profile's names, one read per item.</summary>
    internal static IReadOnlyList<NewsStated> ReadNews(SourceProfile p, IReadOnlyList<NewsItem> news) =>
        [.. news.Select(n => NewsStated.Read(n.Text, p.Names))];
}
