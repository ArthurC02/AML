using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.PublicTextReading.Digest;

internal sealed partial record SaidStep(Telling Told, string Marked, (int From, int To) Part)
{
    private SaidState? _said;
    private ProcedureState? _state;

    public required SaidStep? Before { get; init; }

    public ProcedureState State => _state ??= Said.State == ProcedureState.Executed && !IsCarriedOut ? ProcedureState.Unstated : Said.State;

    public NewsCertainty Certainty => OfCustody && (Told.Certainty, State) == (NewsCertainty.Stated, ProcedureState.Refused) ? NewsCertainty.Negated : Told.Certainty;

    public bool IsEvent => !Told.Trigger.Match.Groups["step"].Success || (Told.Owners.Count > 0 && State == ProcedureState.Executed);

    public bool OfCustody => Told.Trigger.OfCustody;

    private bool IsArrest => Told.Trigger.Type == NewsEventType.Arrest;

    public int ArrestsBefore => IsArrest ? Arrests : 0;

    private int Arrests => Earlier() is { } earlier ? earlier.Arrests + Convert.ToInt32(IsAnotherArrest(earlier)) : 0;

    private SaidState Said => _said ??= new(Told, Marked, Part);

    private bool IsCarriedOut => Told.Owners.Count == 0 || Said.IsArrested || (!IsArrest || Marked.Contains(OwnerForms.Named)) && Earlier()?.State switch
    {
        ProcedureState.Granted or ProcedureState.Executed => true,
        ProcedureState.Refused or ProcedureState.Negated or ProcedureState.Uncertain => false,
        _ => Marked.Contains(OwnerForms.Named) && !Told.Clause.Sentence.Clauses.Exists(c => c.Start < Told.Clause.Start && StateForms.Condition().IsMatch(c.Read)),
    };

    private bool IsAnotherArrest(SaidStep earlier) =>
        IsArrest && Told.Clause != earlier.Told.Clause && (State != ProcedureState.Unstated || Told.Clause.Slots.Date is not null);

    private SaidStep? Earlier()
    {
        var step = Before;
        while (step is not null && !(step.OfCustody && step.Told.Whose == Told.Whose)) step = step.Before;
        return step;
    }

    public static IReadOnlyList<SaidStep> In(NewsSentence sentence, EventOwners owners)
    {
        var read = owners.In(sentence).Take(EventTriggers.MaxTriggers).ToList();
        var unread = sentence.Clauses.SelectMany(c => UnreadWord().Matches(c.Read).Where(m => !c.Triggers.Exists(t => t.At < m.Index + m.Length && m.Index < t.End)),
            (c, m) => owners.Tell(c, new(NewsEventType.Detention, m), read.LastOrDefault(t => t.At < c.Start + m.Index))).Take(EventTriggers.MaxTriggers);
        var told = read.Concat(unread).OrderBy(t => t.At).ToList();
        var written = told.Select(t => t.Clause).Distinct().ToDictionary(c => c, c => StateForms.WithCoListed(owners.Marked(c)));
        SaidStep? last = null;
        return [.. told.Select((t, i) => last = new SaidStep(t, written[t.Clause], PartOf(t, last?.Told, told.ElementAtOrDefault(i + 1))) { Before = last })];
    }

    private static (int From, int To) PartOf(Telling told, Telling? before, Telling? after)
    {
        var clause = told.Clause.Read;
        int Parted(int from, int to, int otherwise) => StateForms.NextStep().Match(clause[from..to]) is { Success: true } next ? from + next.Index : otherwise;
        return (before?.Clause == told.Clause ? Parted(before.Trigger.End, told.Trigger.At, before.Trigger.End) : 0,
            after?.Clause == told.Clause ? Parted(told.Trigger.End, after.Trigger.At, after.Trigger.At) : clause.Length);
    }

    [GeneratedRegex($"(?:{EventWords.SameDayWords})?(?<step>裁押|{StateForms.ExecutedStepWords})")]
    private static partial Regex UnreadWord();
}
