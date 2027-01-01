using System.ComponentModel;
using Aml.Core.SharedKernel;

namespace Aml.Core.PublicTextReading.Digest;

public sealed record PassageQuote(
    [property: Description("引用此原句的事件在 events 中的位置，從 0 起")] IReadOnlyList<int> Events,
    [property: Description("原句在報導全文中的起點（UTF-16 單位，從 0 起）；原句為空、遭截斷、不在全文中或不只一處時省略")] int? Start,
    [property: Description("原句在報導全文中的終點（不含）；沒有起點時省略")] int? End);

public sealed record ReviewPassage(
    [property: Description("報導原文的一段，含前後文；位置不能確定時只有事件的原句")][property: Sensitivity(Sensitivity.Personal)] string Text,
    [property: Description("此段在報導全文中的起點（UTF-16 單位，從 0 起）；位置不能確定時省略")] int? Start,
    [property: Description("此段在報導全文中的終點（不含）；沒有起點時省略")] int? End,
    [property: Description("此段所含的原句與各自的事件；同在一段不表示對象或狀態相同")] IReadOnlyList<PassageQuote> Quotes)
{
    private const int MaxSpan = 420, Margin = 30, MaxGap = 3 * Margin;

    internal static IReadOnlyList<ReviewPassage> Of(IReadOnlyList<UnresolvedQuote> quotes, IReadOnlyList<NewsEvent> events, string text)
    {
        var shared = quotes.Where(q => q.Place is not null).OrderBy(q => q.Place!.Start).ThenBy(q => q.Place!.End).Aggregate(new List<List<UnresolvedQuote>>(), Joined);
        var alone = quotes.Where(q => q.Place is null).Select(q => new ReviewPassage(events[q.Rows[0]].Quote, null, null, [new(q.Rows, null, null)]));
        return [.. shared.Select(near => Around(near, text)), .. alone];
    }

    private static List<List<UnresolvedQuote>> Joined(List<List<UnresolvedQuote>> passages, UnresolvedQuote next)
    {
        if (passages.Count > 0 && IsBeside(passages[^1], next.Place!)) passages[^1].Add(next);
        else passages.Add([next]);
        return passages;
    }

    private static bool IsBeside(List<UnresolvedQuote> near, SourcePlace next)
    {
        var (start, end) = Span(near);
        return next.Start - end <= MaxGap && Math.Max(end, next.End) - start <= MaxSpan;
    }

    private static (int Start, int End) Span(List<UnresolvedQuote> near) => (near[0].Place!.Start, near.Max(q => q.Place!.End));

    private static ReviewPassage Around(List<UnresolvedQuote> near, string text)
    {
        var (start, end) = Span(near);
        (start, end) = (Math.Max(0, start - Margin), Math.Min(text.Length, end + Margin));
        if (SplitsACharacter(text, start)) start++;
        if (SplitsACharacter(text, end)) end--;
        return new(text[start..end], start, end, [.. near.Select(q => new PassageQuote(q.Rows, q.Place!.Start, q.Place.End))]);
    }

    private static bool SplitsACharacter(string text, int at) => at > 0 && at < text.Length && char.IsSurrogatePair(text[at - 1], text[at]);
}
