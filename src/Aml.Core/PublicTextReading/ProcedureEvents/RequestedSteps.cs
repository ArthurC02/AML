using System.Text.RegularExpressions;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal sealed partial class RequestedSteps
{
    private const int LongestJoin = 11;

    private static readonly NewsEventType[] AskedFor =
    [
        NewsEventType.Arrest, NewsEventType.Detention, NewsEventType.Bail, NewsEventType.Search, NewsEventType.AssetRestraint,
        NewsEventType.Indictment, NewsEventType.Appeal, NewsEventType.Confiscation,
    ];

    private readonly string _clause;
    private readonly List<EventTrigger> _steps;
    private readonly List<(int At, EventTrigger? Step)> _requests;

    public RequestedSteps(string clause, List<EventTrigger> triggers)
    {
        _clause = clause;
        _steps = triggers.FindAll(t => AskedFor.Contains(t.Type));
        _requests = [.. Request().Matches(clause).Take(EventTriggers.MaxTriggers).Select(r => (r.Index, StepOf(r)))];
    }

    public bool Asks(EventTrigger step, int from, int to) => _requests.Exists(r => r.At >= from && r.At < to && (!step.OfCustody || IsOf(step, r.Step)));

    private bool IsOf(EventTrigger step, EventTrigger? asked) =>
        asked is not { } first || (!IsAboutHeld(first) && (first.At == step.At || IsJoined(first, step) || IsJoined(step, first)));

    private bool IsAboutHeld(EventTrigger asked) =>
        asked.OfCustody && (Reviewed().IsMatch(_clause.AsSpan(asked.End)) || Undone().IsMatch(_clause.AsSpan(Math.Max(0, asked.At - LongestJoin)..asked.At)));

    private bool IsJoined(EventTrigger first, EventTrigger second) =>
        second.At - first.End is >= 0 and <= LongestJoin && Joined().IsMatch(_clause.AsSpan(first.End, second.At - first.End));

    private EventTrigger? StepOf(Match request)
    {
        var next = _steps.FindIndex(t => t.End > request.Index);
        if (next < 0) return _steps.Count == 0 ? null : _steps[^1];
        if (next == 0 || _steps[next].At <= request.Index) return _steps[next];
        var (since, until) = (_clause[_steps[next - 1].End..request.Index], _clause[(request.Index + request.Length).._steps[next].At]);
        return Decided().IsMatch(until) || (!AskedOf().IsMatch(until) && Named().IsMatch(since)) ? _steps[next - 1] : _steps[next];
    }

    [GeneratedRegex(EventWords.RequestWords)]
    private static partial Regex Request();

    [GeneratedRegex($"[並後改遭仍但]|諭[令知]|獲准|准予|裁准|{EventWords.RefusalWords}")]
    private static partial Regex Decided();

    [GeneratedRegex("^$|[之的]$")]
    private static partial Regex Named();

    [GeneratedRegex($"^(?:{EventWords.CourtWords})?$")]
    private static partial Regex AskedOf();

    [GeneratedRegex("^(?:[^准駁裁諭不聲請]{0,10}(?:[並且及、和與或]|改[以為]?|變更為))?$")]
    private static partial Regex Joined();

    [GeneratedRegex("(?:聲|提|報|呈)請[^，,]{0,6}(?:解除|廢止|撤銷|變更|[覆複]審|檢討)[^，,並且及、和與或為改後刑]{0,6}$")]
    private static partial Regex Undone();

    [GeneratedRegex("^(?:審查|處所|[之的]?必要)")]
    private static partial Regex Reviewed();
}
