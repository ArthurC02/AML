using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.PublicTextReading.Digest.Statements;

internal sealed class EventsToCheck(NewsDigest digest, IReadOnlyList<NewsEvent> events)
{
    private const int MaxTold = 3;

    private static readonly NewsEventType[] Outcomes = [NewsEventType.Indictment, NewsEventType.NonIndictment, NewsEventType.Conviction, NewsEventType.Acquittal];

    private sealed record Told(NewsEvent Event, string Phrase, object Opened)
    {
        public bool Suggested => Event.SuggestedOwner is not null;
    }

    public IEnumerable<string> Lines(Func<NewsEvent, bool> shown, string cite)
    {
        var rows = events.Index().Where(row => shown(row.Item)).GroupBy(row => PassageOf(row.Index) ?? (object)row.Item.Quote, row => row.Item).SelectMany(told => Fullest(told).Select(e => new Told(e, digest.PhraseOf(e), told.Key))).ToList();
        var others = Fullest(rows.Select(row => row.Event)).OrderByDescending(e => Outcomes.Contains(e.Type)).Select(digest.PhraseOf)
            .Concat(rows.Select(row => row.Phrase)).Except(rows.Where(row => row.Suggested).Select(row => row.Phrase)).ToList();
        var opened = rows.OrderBy(row => others.IndexOf(row.Phrase)).Where(row => others.IndexOf(row.Phrase) < MaxTold).GroupBy(row => row.Opened).ToList();
        var lines = opened.GroupBy(one => Phrases(one, opened.Count > 1), one => one.Key as ReviewPassage).ToList();
        var left = others.Count > MaxTold ? NewsSummaryWords.MoreAfter(others.Count - MaxTold) : "";
        return lines.Select((line, i) => NewsSummaryWords.ToCheck(opened.Count > 1 ? line.ToList() : [], line.Key + (i == lines.Count - 1 ? left : ""), cite));
    }

    private static string Phrases(IGrouping<object, Told> opened, bool apart)
    {
        var told = string.Join("；", opened.Select(row => row.Phrase).Distinct());
        return apart && opened.Key is not ReviewPassage { Start: not null } ? NewsSummaryWords.Quoted(told, opened.First().Event.Quote) : told;
    }

    private static List<NewsEvent> Fullest(IEnumerable<NewsEvent> told)
    {
        var suggested = EventsByOwner.Fullest(told.Where(e => e.SuggestedOwner is not null));
        return [.. suggested, .. EventsByOwner.Fullest(told.Where(e => e.SuggestedOwner is null && !suggested.Exists(s => s.Covers(e))))];
    }

    private ReviewPassage? PassageOf(int row) => digest.UnresolvedPassages?.FirstOrDefault(passage => passage.Quotes.Any(quote => quote.Events.Contains(row)));
}
