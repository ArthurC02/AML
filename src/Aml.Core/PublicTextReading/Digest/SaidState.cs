using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;

namespace Aml.Core.PublicTextReading.Digest;

public enum ProcedureState { Unstated, Requested, Granted, Refused, Executed, Negated, Uncertain }

internal sealed partial class SaidState
{
    private const string RuledStep = "裁押";

    private readonly string _clause, _form;
    private readonly bool _askedSoFar, _denied, _grantsNext, _refusedNext;
    private readonly List<Match> _requests, _approvals, _refusals, _executions;

    public SaidState(Telling told, string marked, (int From, int To) part)
    {
        var (step, end) = (told.Trigger.At, told.Trigger.End);
        _clause = told.Clause.Read[..part.To];
        _form = marked[part.From..step] + OwnerForms.Procedure + marked[end..part.To];
        List<Match> In(Regex words) => words.Matches(_clause, part.From).ToList();
        (_approvals, _refusals, _executions) = (In(Approved()), In(Refused()), In(Executed()));
        _requests = In(Requested()).FindAll(r => told.Clause.Requests.Asks(told.Trigger, r.Index, r.Index + 1));
        _askedSoFar = told.Clause.Requests.Asks(told.Trigger, 0, part.To);
        _denied = told.Clause.Sentence.Clauses.Find(c => c.Start > told.Clause.Start) is { } next && StateForms.Denied().IsMatch(next.Read);
        _grantsNext = told.Clause.Triggers.Exists(t => t.At == part.To) && StateForms.EndsInGrant().IsMatch(_form);
        _refusedNext = marked.Contains(OwnerForms.Named) && IsRefusedNext(told);
        State = Of(told);
    }

    public ProcedureState State { get; }

    private IEnumerable<Match> Rulings => _approvals.Concat(_executions);

    private ProcedureState Of(Telling told) => told.Certainty switch
    {
        NewsCertainty.Hedged => ProcedureState.Uncertain,
        NewsCertainty.Negated => _refusals.Count > 0 ? ProcedureState.Refused : ProcedureState.Negated,
        _ => Ruled(told.Trigger) ?? NotRuled(told),
    };

    private ProcedureState? Ruled(EventTrigger step)
    {
        var plain = StateForms.Plain().IsMatch(_form);
        var executed = StateForms.Executed().IsMatch(_form) || (plain && ExecutedStep().IsMatch(step.Word));
        var granted = !_grantsNext && StateForms.Granted().IsMatch(_form);
        if (!executed && !granted && !(plain && step.Word.EndsWith(RuledStep, StringComparison.Ordinal))) return null;
        if (_denied) return ProcedureState.Uncertain;
        return executed ? ProcedureState.Executed : ProcedureState.Granted;
    }

    private ProcedureState NotRuled(Telling told)
    {
        if (_approvals.Exists(IsDenied)) return ProcedureState.Refused;
        if (Rulings.Concat(_requests).Any(IsPlanned)) return ProcedureState.Uncertain;
        if (_requests.Exists(r => StateForms.NotAsked().IsMatch(_clause[..r.Index]))) return ProcedureState.Negated;
        if (_askedSoFar && (told.Certainty == NewsCertainty.Requested || _requests.Exists(r => r.Index < told.Trigger.At))) return _refusedNext ? ProcedureState.Refused : ProcedureState.Requested;
        return Rulings.Any(IsNegated) ? ProcedureState.Negated : ProcedureState.Unstated;
    }

    private static bool IsRefusedNext(Telling told)
    {
        var (clause, clauses) = (told.Clause, told.Clause.Sentence.Clauses);
        var next = clauses.IndexOf(clause) + 1;
        return told.Owners.Count == 1 && clause.Triggers.Count == 1 && next < clauses.Count
            && StateForms.RefusesTheRequest().IsMatch(clauses[next].Read) && !clauses.Take(next - 1).Any(c => Requested().IsMatch(c.Read))
            && !clauses.Skip(next).Any(c => c.Triggers.Exists(t => t.OfCustody));
    }

    private bool IsNegated(Match word) => SentenceText.Negated(_clause, word.Index);

    private bool IsPlanned(Match word) => StateForms.Planned().IsMatch(_clause[..word.Index]);

    private bool IsDenied(Match approval) => _refusals.Exists(r => r.Index < approval.Index && r.Index + r.Length >= approval.Index + approval.Length);

    [GeneratedRegex(EventWords.RequestWords)]
    private static partial Regex Requested();

    [GeneratedRegex(StateForms.ApprovalWords)]
    private static partial Regex Approved();

    [GeneratedRegex($"(?:不(?:予|獲|同意)?|拒絕)(?:批准|核准|裁准|准予|裁定)|不獲准|{EventWords.RefusalWords}|不予|免予")]
    internal static partial Regex Refused();

    [GeneratedRegex($"執行|{StateForms.ExecutedStepWords}")]
    private static partial Regex Executed();

    [GeneratedRegex($"(?:{StateForms.ExecutedStepWords})$")]
    private static partial Regex ExecutedStep();
}
