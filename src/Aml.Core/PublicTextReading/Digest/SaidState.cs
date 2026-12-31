using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;

namespace Aml.Core.PublicTextReading.Digest;

internal enum ProcedureState { Unstated, Requested, Granted, Refused, Executed, Negated, Uncertain }

internal sealed partial class SaidState
{
    private const string RuledStep = "裁押", ExecutedStep = "送押";

    private readonly string _clause, _form;
    private readonly bool _askedSoFar;
    private readonly List<Match> _requests, _approvals, _refusals, _executions;

    public SaidState(Telling told, string marked, (int From, int To) part)
    {
        var (step, end) = (told.Trigger.At, told.Trigger.End);
        _clause = told.Clause.Read;
        _form = marked[part.From..step] + OwnerForms.Procedure + marked[end..part.To];
        List<Match> In(Regex words) => [.. words.Matches(_clause).Where(m => m.Index >= part.From && m.Index + m.Length <= part.To)];
        (_requests, _approvals, _refusals, _executions) = (In(Requested()), In(Approved()), In(Refused()), In(Executed()));
        _askedSoFar = Requested().Match(_clause) is { Success: true } asked && asked.Index < part.To;
        State = Of(told);
        Words = [.. _requests.Concat(Deciding(State)).OrderBy(m => m.Index)];
    }

    public ProcedureState State { get; }
    public IReadOnlyList<Match> Words { get; }

    private IEnumerable<Match> Rulings => _approvals.Concat(_executions);

    private ProcedureState Of(Telling told) => told.Certainty switch
    {
        NewsCertainty.Hedged => ProcedureState.Uncertain,
        NewsCertainty.Negated => _refusals.Count > 0 ? ProcedureState.Refused : ProcedureState.Negated,
        _ when told.Trigger.Type == NewsEventType.Appeal && _refusals.Exists(r => !IsNegated(r)) => ProcedureState.Refused,
        _ => Ruled(told.Trigger) ?? NotRuled(told),
    };

    private ProcedureState? Ruled(EventTrigger step)
    {
        var plain = StateForms.Plain().IsMatch(_form);
        if (StateForms.Executed().IsMatch(_form) || (plain && step.Word.EndsWith(ExecutedStep, StringComparison.Ordinal))) return ProcedureState.Executed;
        return StateForms.Granted().IsMatch(_form) || (plain && step.Word.EndsWith(RuledStep, StringComparison.Ordinal)) ? ProcedureState.Granted : null;
    }

    private ProcedureState NotRuled(Telling told)
    {
        if (_approvals.Exists(IsDenied)) return ProcedureState.Refused;
        if (Rulings.Concat(_requests).Any(IsPlanned)) return ProcedureState.Uncertain;
        if (_requests.Exists(r => StateForms.NotAsked().IsMatch(_clause[..r.Index]))) return ProcedureState.Negated;
        if (_askedSoFar && (told.Certainty == NewsCertainty.Requested || _requests.Exists(r => r.Index < told.Trigger.At))) return ProcedureState.Requested;
        return Rulings.Any(IsNegated) ? ProcedureState.Negated : ProcedureState.Unstated;
    }

    private IEnumerable<Match> Deciding(ProcedureState state) => state switch
    {
        ProcedureState.Granted => _approvals,
        ProcedureState.Refused => _refusals,
        ProcedureState.Executed => _executions,
        ProcedureState.Negated => Rulings.Where(IsNegated),
        _ => [],
    };

    private bool IsNegated(Match word) => SentenceText.Negated(_clause, word.Index);

    private bool IsPlanned(Match word) => StateForms.Planned().IsMatch(_clause[..word.Index]);

    private bool IsDenied(Match approval) => _refusals.Exists(r => r.Index < approval.Index && r.Index + r.Length >= approval.Index + approval.Length);

    [GeneratedRegex(StateForms.RequestWords)]
    private static partial Regex Requested();

    [GeneratedRegex(StateForms.ApprovalWords)]
    private static partial Regex Approved();

    [GeneratedRegex($"(?:不(?:予|獲|同意)?|拒絕)(?:批准|核准|裁准|准予|裁定)|不獲准|{EventWords.RefusalWords}|不予|免予")]
    private static partial Regex Refused();

    [GeneratedRegex("執行|送押")]
    private static partial Regex Executed();
}
