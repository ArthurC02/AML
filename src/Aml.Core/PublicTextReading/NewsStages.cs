using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Aml.Core.PublicTextReading.Stages.Vote;

namespace Aml.Core.PublicTextReading;

public static class NewsStages
{
    public const string NewsItemsDiffer = "STAGE_NEWS_ITEMS_DIFFER";

    public static readonly IReadOnlySet<string> ReasonCodes =
        new HashSet<string>([StageVote.ReadersDisagree, StageVote.ReaderNoAnswer, NewsItemsDiffer, StageBasis.SecondLookConfirmed], StringComparer.Ordinal);

    public static bool QuoteFound(string quote, string text) => QuoteGrounding.Grounded(quote, text);

    internal static (StageReading Reading, IReadOnlyList<string> Codes, IReadOnlyList<StageReaderResult>? Readers) Read(
        IReadOnlyList<string> news, IReadOnlyList<string> names, IReadOnlyList<IStageReader> stageReaders)
    {
        var several = news.Count > 1;
        var items = news.Select(text => StageVote.Read(text, names, stageReaders)).ToArray();
        if (SecondLook.Replay(stageReaders) is { } replay) SecondLook.Apply(items, replay.Revisit(SecondLook.Items(items, news), names));
        var differ = items.Select(x => x.Reading.Stage).Where(s => s != LegalStage.Unknown).Distinct().Count() > 1;
        var reading = several && (differ || items.Any(x => x.NoAnswer)) ? new StageReading(LegalStage.Unknown, null) : LastKnown(items);
        return (reading, Codes(items, differ, reading.Basis), stageReaders.Count == 0 ? null
            : [.. items.SelectMany((x, i) => several ? x.Readers.Select(r => r with { Item = i + 1 }) : x.Readers)]);
    }

    private static StageReading LastKnown(StageVoteResult[] items)
    {
        var last = Array.FindLastIndex(items, x => x.Reading.Stage != LegalStage.Unknown);
        return items[last < 0 ? ^1 : last].Reading;
    }

    private static List<string> Codes(StageVoteResult[] items, bool differ, string? basis)
    {
        var codes = new List<string>();
        if (items.Any(x => x.Disagree)) codes.Add(StageVote.ReadersDisagree);
        if (items.Any(x => x.NoAnswer)) codes.Add(StageVote.ReaderNoAnswer);
        if (differ) codes.Add(NewsItemsDiffer);
        if (basis == StageBasis.SecondLookConfirmed) codes.Add(basis);
        return codes;
    }
}
