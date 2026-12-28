using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal sealed record ReadItem(int Number, NewsItem Item, string SourceId, NewsStated Stated);

internal sealed record PairTexts(IReadOnlyList<ReadItem> News, NotesEvents.Reading? Notes)
{
    internal static PairTexts Of(ScreenedPair pair, IReadOnlyList<NewsStated> stated, List<Finding> findings)
    {
        var notes = PairNotes.ReadNotes(pair, findings);
        return new(Items(pair, stated, findings), notes);
    }

    internal static IReadOnlyList<ReadItem> Items(ScreenedPair pair) => Items(pair, ReadNews(pair.Profile, pair.News), findings: []);

    private static IReadOnlyList<ReadItem> Items(ScreenedPair pair, IReadOnlyList<NewsStated> stated, List<Finding> findings) =>
        [.. pair.News.Select((n, i) => new ReadItem(i + 1, n, n.SourceId(pair.Profile.ProfileKey, i), NewsStatedCheck.WithRealBirthDates(stated[i], pair.AsOf, findings)))];

    internal static IReadOnlyList<NewsStated> ReadNews(SourceProfile p, IReadOnlyList<NewsItem> news) =>
        [.. news.Select(n => NewsStated.Read(n.Text, p.Names))];
}
