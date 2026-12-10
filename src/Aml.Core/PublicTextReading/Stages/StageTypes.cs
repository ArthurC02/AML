using System.ComponentModel;

namespace Aml.Core.PublicTextReading.Stages;

public enum LegalStage { Unknown, Alleged, Indicted, Wanted, Convicted, Acquitted, Dismissed }

/// <summary>What one reader of the attached news read as the person's legal stage (watchlist-and-adverse-information.md#three-readers).</summary>
public sealed record StageReaderResult(
    [property: Description("讀取者：rules（規則）、classifier（階段分類模型）、llm（大型語言模型）或 second-look（第二次判讀）")] string Reader,
    [property: Description("此讀取者讀出的法律階段；模型回答缺值時省略（STAGE_READER_NO_ANSWER），與回答 UNKNOWN 不同")] LegalStage? Stage,
    [property: Description("規則的依據，見 /api/codes；僅 rules 有")] string? Basis = null,
    [property: Description("模型引用的原文；沒有引文時省略")] string? Quote = null,
    [property: Description("去除空白後，引文是否出現在新聞原文中；沒有引文時省略")] bool? QuoteInText = null,
    [property: Description("讀的是第幾則附加新聞（依附加新聞順序，從 1 起）；只有一則時省略")] int? Item = null,
    [property: Description("第二次判讀適用的不一致類型；僅 second-look 有，見 /api/codes")] string? Pattern = null,
    [property: Description("第二次判讀的原文查核結果；僅 second-look 有，見 /api/codes")] string? Outcome = null);

/// <summary>Read gives the stage, or null when this rule does not speak.</summary>
internal sealed record StageRule<T>(string Code, Func<T, LegalStage?> Read);

/// <summary>The codes of kind LEGAL_STAGE_BASIS in /api/codes.</summary>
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

/// <summary>From the rules, Basis is null exactly when the stage is UNKNOWN; from the vote, a STAGE_VOTE_* may come with UNKNOWN.</summary>
internal readonly record struct StageReading(LegalStage Stage, string? Basis);

internal readonly record struct StageVoteResult(StageReading Reading, bool Disagree, bool NoAnswer, IReadOnlyList<StageReaderResult> Readers);

/// <summary>Stage null: the ruling does not say; Basis null when no reader spoke.</summary>
internal readonly record struct RulingResult(bool Judgment, LegalStage? Stage, bool Defendant, string? Basis);

/// <summary>A judgment or a court's release of its ruling, read once (<see cref="RulingForm.Parse"/>).</summary>
internal sealed class RulingText
{
    /// <summary>A court's press release (no party lines); else a judgment with 主文.</summary>
    public bool Release { get; init; }

    public bool HasHeading { get; init; }

    /// <summary>The lines under the heading to the order's end; of a release with no heading, all its lines.</summary>
    public string[] Block { get; init; } = [];

    public string[] All { get; init; } = [];

    /// <summary>The person's names; with 被告 when they are the only defendant.</summary>
    public List<string> Own { get; init; } = [];

    public bool Defendant { get; init; }

    private string? orderText, wholeText;

    public string OrderText => orderText ??= RulingForm.Text(this, Block);

    public string WholeText => wholeText ??= RulingForm.Text(this, All);
}

internal readonly record struct SentenceScope(string Text, bool Own, bool Attributable);

/// <summary><see cref="Other"/>: the clause speaks of a co-defendant; <see cref="Unnamed"/>: the text never names the person.</summary>
internal readonly record struct ClauseScope(string Clause, bool Mine, SentenceScope Sentence, bool Bystander, bool Other, bool Unnamed);
