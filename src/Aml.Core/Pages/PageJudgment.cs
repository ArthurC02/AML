using System.ComponentModel;
using Aml.Core.Shared;

namespace Aml.Core.Pages;

/// <summary>What kind of finance-related negative content a page holds, as the page judgment reads it (external-sources.md#page-judgment).</summary>
public enum PageCategory { None, Crime, Regulatory, Civil, OtherCrime, ScamClaim, ProductComplaint }

/// <summary>What a page's category is worth, by a fixed rule (<see cref="PageJudgments.Tier"/>), never the model's answer.</summary>
public enum PageTier { NotNegative, Key, Reference, Counted }

public enum PagePartyKind { Person, Firm, Product }

/// <summary>Whether the page judgment answered: JUDGED, or UNANSWERED (a call failed, timed out, was not made for want of time,
/// or its reply could not be read; nothing is imputed).</summary>
public enum PageJudgmentStatus { Judged, Unanswered }

/// <summary>A party of the page's negative event as the model listed it, kept only when written in the page's text.</summary>
public sealed record PageParty(
    [property: Description("當事人名稱，照網頁原文")][property: Sensitivity(Sensitivity.Personal)] string Name,
    [property: Description("PERSON 自然人、FIRM 公司或機構、PRODUCT 金融商品")] PagePartyKind Kind);

/// <summary>One model answer for one text (a whole page or one piece of it).</summary>
public sealed record PageJudgeAnswer(PageCategory Category, bool Organised, IReadOnlyList<PageParty> Parties);

/// <summary>The page judgment of a received page, from its text alone: displayed; for a legal-person subject its FIRM parties
/// are candidates and its tier decides their condition (external-sources.md#a-firm-named-on-a-received-page); it decides nothing else.</summary>
public sealed record PageJudgment(
    [property: Description("JUDGED 已判斷；UNANSWERED 模型回答缺值")] PageJudgmentStatus Status,
    [property: Description("網頁類別；UNANSWERED 時省略")] PageCategory? Category,
    [property: Description("受害人是否已集結（只在 SCAM_CLAIM 時可能為 true）")] bool Organised,
    [property: Description("依類別的固定規則給的層級；UNANSWERED 時省略")] PageTier? Tier,
    [property: Description("負面事件的當事人，每一個都寫在網頁內文中；最多 30 個")] IReadOnlyList<PageParty> Parties,
    [property: Description("判斷模型的名稱與提示詞雜湊")] string? Version);

/// <summary>
/// A model that judges a page's text (external-sources.md#page-judgment): the category, whether victims are organised, and
/// the parties. It is given the page text only. A missing answer is never imputed.
/// </summary>
public interface IPageJudge
{
    /// <summary>The model and prompt the answers come from.</summary>
    string Version { get; }

    /// <summary>One call, cut off after <paramref name="timeout"/> as well as the judge's own per-call timeout. Null when there
    /// is no usable answer (a failed call, a timeout, a reply that cannot be read). The caller's <paramref name="ct"/>
    /// cancels the call and throws <see cref="OperationCanceledException"/>.</summary>
    Task<PageJudgeAnswer?> JudgeAsync(string text, TimeSpan timeout, CancellationToken ct);
}

/// <summary>The page judgment's fixed rules: how a page is sent in pieces, how the pieces' answers combine, and the tier.</summary>
public static class PageJudgments
{
    /// <summary>A text up to this length goes in one call; a longer one in pieces of <see cref="PieceLength"/> overlapping by <see cref="PieceOverlap"/>.</summary>
    public const int WholeTextLimit = 9000, PieceLength = 6000, PieceOverlap = 500;

    /// <summary>The most parties a page keeps.</summary>
    public const int MaxParties = 30;

    /// <summary>The longest judge version a judgment may carry (the model's name and the prompt's hash): the bank refuses a
    /// longer one from the platform, and a host whose judge would give one does not start.</summary>
    public const int MaxVersionLength = 200;

    /// <summary>The tier table.</summary>
    public static PageTier Tier(PageCategory category, bool organised) => category switch
    {
        PageCategory.Crime or PageCategory.Regulatory => PageTier.Key,
        PageCategory.ScamClaim => organised ? PageTier.Key : PageTier.Reference,
        PageCategory.Civil or PageCategory.OtherCrime => PageTier.Reference,
        PageCategory.ProductComplaint => PageTier.Counted,
        _ => PageTier.NotNegative,
    };

    // The order in which the pieces' answers combine: the first is the highest.
    private static int Rank(PageJudgeAnswer a) => a.Category switch
    {
        PageCategory.Crime => 0,
        PageCategory.Regulatory => 1,
        PageCategory.ScamClaim => a.Organised ? 2 : 3,
        PageCategory.Civil => 4,
        PageCategory.OtherCrime => 5,
        PageCategory.ProductComplaint => 6,
        _ => 7,
    };

    /// <summary>The pieces a text is sent in: the whole text up to <see cref="WholeTextLimit"/>; else, from each piece's start,
    /// the rest of the text when no more than <see cref="PieceLength"/> + <see cref="PieceOverlap"/> is left (a shorter tail is
    /// not worth a call of its own), otherwise <see cref="PieceLength"/> characters with the next starting
    /// <see cref="PieceLength"/> − <see cref="PieceOverlap"/> later. A last piece after the first is 1,001 to 6,500 characters.</summary>
    public static IReadOnlyList<(int Start, int Length)> Pieces(int length)
    {
        if (length <= WholeTextLimit) return [(0, length)];
        var pieces = new List<(int, int)>();
        for (var start = 0; ; start += PieceLength - PieceOverlap)
        {
            if (start + PieceLength + PieceOverlap >= length) { pieces.Add((start, length - start)); return pieces; }
            pieces.Add((start, PieceLength));
        }
    }

    /// <summary>Judges a page's text (in its reading fold) by <paramref name="ask"/>, one question a piece, in order; the first
    /// missing answer makes the page UNANSWERED and no further piece is asked. <paramref name="version"/> is the judge's.</summary>
    public static async Task<PageJudgment> JudgeAsync(string text, Func<string, Task<PageJudgeAnswer?>> ask, string version)
    {
        text = TextFolding.ForReading(text);
        var answers = new List<PageJudgeAnswer>();
        foreach (var (start, length) in Pieces(text.Length))
        {
            if (await ask(text.Substring(start, length)).ConfigureAwait(false) is not { } answer)
                return new(PageJudgmentStatus.Unanswered, null, false, null, [], version);
            answers.Add(answer);
        }
        var chosen = answers.MinBy(Rank)!;
        var organised = chosen.Category == PageCategory.ScamClaim && chosen.Organised;
        var parties = answers.Where(a => a.Category != PageCategory.None).SelectMany(a => a.Parties)
            .Select(p => p with { Name = p.Name.Trim() })
            .Where(p => p.Name.Length > 0 && text.Contains(p.Name, StringComparison.OrdinalIgnoreCase))
            .Distinct().Take(MaxParties).ToList();
        return new(PageJudgmentStatus.Judged, chosen.Category, organised, Tier(chosen.Category, organised), parties, version);
    }
}
