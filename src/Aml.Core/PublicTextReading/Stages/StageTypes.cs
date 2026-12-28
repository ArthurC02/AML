using System.ComponentModel;

namespace Aml.Core.PublicTextReading.Stages;

public enum LegalStage { Unknown, Alleged, Indicted, Wanted, Convicted, Acquitted, Dismissed }

public sealed record StageAnswer(LegalStage Stage, string? Quote = null);

public sealed record StageReaderResult(
    [property: Description("讀取者：rules（規則）、classifier（階段分類模型）、llm（大型語言模型）或 second-look（第二次判讀）")] string Reader,
    [property: Description("此讀取者讀出的法律階段；模型回答缺值時省略（STAGE_READER_NO_ANSWER），與回答 UNKNOWN 不同")] LegalStage? Stage,
    [property: Description("規則的依據，見 /api/v1/codes；僅 rules 有")] string? Basis = null,
    [property: Description("模型引用的原文；沒有引文時省略")] string? Quote = null,
    [property: Description("去除空白後，引文是否出現在新聞原文中；沒有引文時省略")] bool? QuoteInText = null,
    [property: Description("讀的是第幾則附加新聞（依附加新聞順序，從 1 起）；只有一則時省略")] int? Item = null,
    [property: Description("第二次判讀適用的不一致類型；僅 second-look 有，見 /api/v1/codes")] string? Pattern = null,
    [property: Description("第二次判讀的原文查核結果；僅 second-look 有，見 /api/v1/codes")] string? Outcome = null,
    [property: Description("大型語言模型的名稱與提示詞雜湊；僅 llm 與 second-look 有")] string? Version = null)
{
    public static StageReaderResult Of(string reader, StageAnswer? answer, string text)
    {
        var quote = string.IsNullOrEmpty(answer?.Quote) ? null : answer.Quote;
        return new(reader, answer?.Stage, Quote: quote, QuoteInText: quote is null ? null : QuoteGrounding.Grounded(quote, text));
    }
}

internal static class StageBasis
{
    internal const string OrderUnderHeading = "STAGE_ORDER_UNDER_HEADING";
    internal const string ReleaseWholeText = "STAGE_RELEASE_WHOLE_TEXT";
    internal const string ProceedsConfiscated = "STAGE_PROCEEDS_CONFISCATED";
    internal const string SentencedByRowNumber = "STAGE_SENTENCED_BY_ROW_NUMBER";

    internal const string Keyword = "STAGE_KEYWORD";

    internal const string UnderInvestigation = "STAGE_UNDER_INVESTIGATION";

    internal const string OfficialWantedList = "STAGE_OFFICIAL_WANTED_LIST";

    internal const string VoteUnanimous = "STAGE_VOTE_UNANIMOUS";
    internal const string VoteMajority = "STAGE_VOTE_MAJORITY";
    internal const string VoteSplit = "STAGE_VOTE_SPLIT";

    internal const string SecondLookConfirmed = "STAGE_SECOND_LOOK_CONFIRMED";
}

internal readonly record struct StageReading(LegalStage Stage, string? Basis);
