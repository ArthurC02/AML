namespace Aml.Core.Screening.Stage;

/// <summary>The legal stage of a person in one or more news texts: attached news items, or a received page's text.</summary>
public static class NewsStages
{
    public const string NewsItemsDiffer = "STAGE_NEWS_ITEMS_DIFFER";

    /// <summary>Every condition reason code <see cref="Read"/> can give: what a stage reading made elsewhere may carry.</summary>
    public static readonly IReadOnlySet<string> ReasonCodes =
        new HashSet<string>([StageVote.ReadersDisagree, StageVote.ReaderNoAnswer, NewsItemsDiffer, StageBasis.SecondLookConfirmed], StringComparer.Ordinal);

    /// <summary>Whether a stage reader's quote is found in the text it read, as the readers find it when they mark a quote
    /// in the text (<see cref="StageReaderResult.QuoteInText"/>): each part between ellipses, without white space, in the
    /// text's reading fold.</summary>
    public static bool QuoteFound(string quote, string text) => SecondLook.Grounded(quote, text);

    /// <summary>
    /// The stage of the Profile person in its attached news: each item is read as one text is (the rules, voted with the
    /// configured models, <see cref="StageVote"/>), then the items are set side by side. An item that reads no stage says
    /// nothing; when every item that reads one reads the same, that stage stands (with the basis of the last such item);
    /// when they differ, UNKNOWN with STAGE_NEWS_ITEMS_DIFFER, for a reviewer to read. A missing model answer in any item
    /// is UNKNOWN with STAGE_READER_NO_ANSWER whatever the others read, never their stage. One item: that item's vote, readers without an item number.
    /// The texts and the names come in their reading fold (TextFolding.ForReading): both callers fold them once.
    /// </summary>
    internal static (StageReading Reading, IReadOnlyList<string> Codes, IReadOnlyList<StageReaderResult>? Readers) Read(
        IReadOnlyList<string> news, IReadOnlyList<string> names, IReadOnlyList<IStageReader> stageReaders)
    {
        var several = news.Count > 1;
        var items = news.Select(text =>
        {
            var rules = LegalStageReading.FromNews(text, names);
            return stageReaders.Count == 0 ? new StageVoteResult(rules, false, false, []) : StageVote.Read(rules, text, names, stageReaders);
        }).ToArray();
        SecondLook.Apply(items, news, names, stageReaders);
        var noAnswerAnywhere = items.Any(x => x.NoAnswer);
        var known = items.Where(x => x.Reading.Stage != LegalStage.Unknown).ToList();
        var differ = known.Select(x => x.Reading.Stage).Distinct().Count() > 1;
        var reading = several && (noAnswerAnywhere || differ) ? new StageReading(LegalStage.Unknown, null)
            : known.Count > 0 ? known[^1].Reading
            : items[^1].Reading;
        var codes = new[]
        {
            items.Any(x => x.Disagree) ? StageVote.ReadersDisagree : null,
            noAnswerAnywhere ? StageVote.ReaderNoAnswer : null,
            differ ? NewsItemsDiffer : null,
            reading.Basis == StageBasis.SecondLookConfirmed ? StageBasis.SecondLookConfirmed : null,
        }.OfType<string>().ToList();
        return (reading, codes, stageReaders.Count == 0 ? null
            : [.. items.SelectMany((x, i) => several ? x.Readers.Select(r => r with { Item = i + 1 }) : x.Readers)]);
    }
}
