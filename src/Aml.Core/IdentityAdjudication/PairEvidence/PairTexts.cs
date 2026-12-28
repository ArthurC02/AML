using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal sealed record ReadItem(int Number, NewsItem Item, string SourceId, NewsStated Stated);

internal sealed record PairTexts(IReadOnlyList<ReadItem> News, NotesEvents.Reading? Notes)
{
    internal static IReadOnlyList<ReadItem> Items(ScreenedPair pair) => Items(pair, findings: []);

    internal static IReadOnlyList<ReadItem> Items(ScreenedPair pair, List<Finding> findings) =>
        [.. pair.News.Select((n, i) => new ReadItem(i + 1, n, n.SourceId(pair.Profile.ProfileKey, i),
            NewsStatedCheck.WithRealBirthDates(NewsStated.Read(n.Text, pair.Profile.Names), pair.AsOf, findings)))];
}
