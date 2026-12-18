namespace Aml.Core.PublicTextReading.ProcedureEvents;

/// <summary>Whose claim an event is: the attribution cue before its keyword (watchlist-and-adverse-information.md#news-digest).</summary>
internal static class EventAttribution
{
    // The nearest attribution cue before the keyword, unless a contrast comes after it; without one the report says it.
    public static NewsSource Source(string blanked, int sentence, int trigger)
    {
        var from = Math.Max(sentence, trigger - EventCertainty.CueWindow);
        var window = blanked.AsSpan(from, trigger - from);
        var (at, source) = (-1, NewsSource.Media);
        foreach (var (cue, kind) in AttributionCues) (at, source) = Nearer((at, source), (window.LastIndexOf(cue, StringComparison.Ordinal), kind));
        if (at < 0) return NewsSource.Media;
        // A denial (否認犯行，…) is the defendant's own clause, not what the report goes on to say.
        if (source == NewsSource.Defence && window[at..].IndexOfAny('，', ',') >= 0) return NewsSource.Media;
        return ContrastAfter(window, at) ? NewsSource.Media : source;
    }

    // On a tie the cue listed first stays.
    private static (int At, NewsSource Source) Nearer((int At, NewsSource Source) kept, (int At, NewsSource Source) cue) => cue.At > kept.At ? cue : kept;

    private static bool ContrastAfter(ReadOnlySpan<char> window, int at)
    {
        var contrasts = EventCertainty.Contrasts;
        var i = 0;
        while (i < contrasts.Length && window.LastIndexOf("，" + contrasts[i], StringComparison.Ordinal) <= at) i++;
        return i < contrasts.Length;
    }

    // Source-introducing predicates (FactBank, PARC): whose claim the event is.
    private static readonly (string Cue, NewsSource Source)[] AttributionCues =
    [
        .. new[] { "檢方指控", "檢方認定", "檢方指出", "檢方調查", "檢方查出", "起訴書指出", "起訴書", "檢調", "檢警", "警方調查", "警方指出", "警方查出",
            "調查局指出", "檢察官認定", "檢察官指出", "據檢方", "據警方" }.Select(c => (c, NewsSource.Investigators)),
        .. new[] { "判決指出", "判決書", "判決認定", "法院認定", "法院指出", "法院審理", "合議庭", "法官認為" }.Select(c => (c, NewsSource.Court)),
        .. new[] { "否認", "堅稱", "辯稱", "喊冤", "律師表示", "律師指出" }.Select(c => (c, NewsSource.Defence)),
        .. new[] { "據了解", "據悉", "據報", "據傳", "傳出", "消息指出", "知情人士" }.Select(c => (c, NewsSource.UnnamedSource)),
    ];
}
