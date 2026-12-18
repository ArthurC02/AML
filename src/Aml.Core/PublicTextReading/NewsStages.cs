using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Rules;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Aml.Core.PublicTextReading.Stages.Vote;

namespace Aml.Core.PublicTextReading;

/// <summary>The legal stage of a person in one or more news texts: attached news items, or a received page's text.</summary>
public static class NewsStages
{
    public const string NewsItemsDiffer = "STAGE_NEWS_ITEMS_DIFFER";

    /// <summary>What a stage reading made elsewhere may carry.</summary>
    public static readonly IReadOnlySet<string> ReasonCodes =
        new HashSet<string>([StageVote.ReadersDisagree, StageVote.ReaderNoAnswer, NewsItemsDiffer, StageBasis.SecondLookConfirmed], StringComparer.Ordinal);

    public static bool QuoteFound(string quote, string text) => QuoteGrounding.Grounded(quote, text);

    /// <summary>Items that read a stage must agree; a missing answer in any item is UNKNOWN. Texts come in their reading fold.</summary>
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
