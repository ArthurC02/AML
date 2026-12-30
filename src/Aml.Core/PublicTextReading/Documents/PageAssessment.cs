using System.ComponentModel;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Documents;

public enum PageCategory { None, Crime, Regulatory, Civil, OtherCrime, ScamClaim, ProductComplaint }

public enum PageTier { NotNegative, Key, Reference, Counted }

public enum PagePartyKind { Person, Firm, Product }

public enum PageAssessmentStatus { Assessed, Unanswered }

public sealed record PageParty(
    [property: Description("當事人名稱，照網頁原文")][property: Sensitivity(Sensitivity.Personal)] string Name,
    [property: Description("PERSON 自然人、FIRM 公司或機構、PRODUCT 金融商品")] PagePartyKind Kind);

public sealed record PageAssessorAnswer(PageCategory Category, bool Organised, IReadOnlyList<PageParty> Parties);

public sealed record PageAssessment(
    [property: Description("ASSESSED 已判斷；UNANSWERED 模型回答缺值")] PageAssessmentStatus Status,
    [property: Description("網頁類別；UNANSWERED 時省略")] PageCategory? Category,
    [property: Description("受害人是否已集結（只在 SCAM_CLAIM 時可能為 true）")] bool Organised,
    [property: Description("依類別的固定規則給的層級；UNANSWERED 時省略")] PageTier? Tier,
    [property: Description("負面事件的當事人，每一個都寫在網頁內文中；最多 30 個")] IReadOnlyList<PageParty> Parties,
    [property: Description("判斷模型的名稱與提示詞雜湊")] string? Version)
{
    internal bool IsNotNegative => Tier == PageTier.NotNegative;

    internal IEnumerable<string> Firms => Status == PageAssessmentStatus.Assessed ? Parties.Where(p => p.Kind == PagePartyKind.Firm).Select(p => p.Name) : [];
}

public interface IPageAssessor
{
    string Version { get; }

    Task<PageAssessorAnswer?> AssessAsync(string text, TimeSpan timeout, CancellationToken ct);
}

public static class PageAssessments
{
    public const int WholeTextLimit = 9000, PieceLength = 6000, PieceOverlap = 500;

    public const int MaxParties = 30;

    public const int MaxVersionLength = 200;

    public static PageTier Tier(PageCategory category, bool organised) => category switch
    {
        PageCategory.Crime or PageCategory.Regulatory => PageTier.Key,
        PageCategory.ScamClaim => organised ? PageTier.Key : PageTier.Reference,
        PageCategory.Civil or PageCategory.OtherCrime => PageTier.Reference,
        PageCategory.ProductComplaint => PageTier.Counted,
        _ => PageTier.NotNegative,
    };

    private static int Rank(PageAssessorAnswer a) => a.Category switch
    {
        PageCategory.Crime => 0,
        PageCategory.Regulatory => 1,
        PageCategory.ScamClaim => a.Organised ? 2 : 3,
        PageCategory.Civil => 4,
        PageCategory.OtherCrime => 5,
        PageCategory.ProductComplaint => 6,
        _ => 7,
    };

    public static IReadOnlyList<(int Start, int Length)> Pieces(int length)
    {
        if (length <= WholeTextLimit) return [(0, length)];
        var pieces = new List<(int, int)>();
        var start = 0;
        for (; start + PieceLength + PieceOverlap < length; start += PieceLength - PieceOverlap)
            pieces.Add((start, PieceLength));
        pieces.Add((start, length - start));
        return pieces;
    }

    public static async Task<PageAssessment> AssessAsync(string text, Func<string, Task<PageAssessorAnswer?>> ask, string version)
    {
        text = TextFolding.ForReading(text);
        var pieces = Pieces(text.Length);
        Task<PageAssessorAnswer?> AskPiece(int i) => ask(text.Substring(pieces[i].Start, pieces[i].Length));
        var answers = new List<PageAssessorAnswer>();
        while (answers.Count < pieces.Count && await AskPiece(answers.Count).ConfigureAwait(false) is { } answer)
            answers.Add(answer);
        if (answers.Count < pieces.Count) return new(PageAssessmentStatus.Unanswered, null, false, null, [], version);
        var chosen = answers.MinBy(Rank)!;
        var organised = chosen.Category == PageCategory.ScamClaim && chosen.Organised;
        return new(PageAssessmentStatus.Assessed, chosen.Category, organised, Tier(chosen.Category, organised), PartiesWrittenIn(text, answers), version);
    }

    private static List<PageParty> PartiesWrittenIn(string text, IEnumerable<PageAssessorAnswer> answers) =>
        answers.Where(a => a.Category != PageCategory.None).SelectMany(a => a.Parties)
            .Select(p => p with { Name = p.Name.Trim() })
            .Where(p => p.Name.Length > 0 && text.Contains(p.Name, StringComparison.OrdinalIgnoreCase))
            .Distinct().Take(MaxParties).ToList();
}
