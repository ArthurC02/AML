using Aml.Core.PublicTextReading.NamedPersons;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal sealed record Telling(NewsClause Clause, EventTrigger Trigger, List<Mention> Owners, NewsCertainty Certainty)
{
    public (string Whose, int End, NewsClause Clause)? LastPerson { get; init; }
    public bool AfterAnothers { get; init; }

    public int At => Clause.Start + Trigger.At;
    public int End => Clause.Start + Trigger.End;
    public string Whose => Owners.Count > 0 ? string.Join('|', Owners.Select(o => o.Key)) : $"{At}";
}

internal sealed record SentenceAmounts(List<Telling> Told, EventOwners Owners)
{
    public string? Of(List<Telling> told) => told[0].Owners.Count > 1 ? null : told.Select(t => t.Clause.Amount).FirstOrDefault(a => a is not null)
        ?? told[0].Clause.Sentence.AmountClauses.Find(c => told.Exists(t => Takes(t, c)))?.Amount;

    private bool Takes(Telling told, NewsClause amount)
    {
        if (told.Trigger.Type == NewsEventType.Bail ? !amount.MayPayBail : amount.PaysBail) return false;
        var (named, owner) = (Owners.NamedBetween(amount.Start, amount.End).ToList(), told.Owners.FirstOrDefault()?.Key);
        if (named.Count > 0) return named is [var only] && only == owner && ReferenceEquals(Beside(amount, Told.FindAll(t => t.Whose == only)), told.Clause);
        if (amount.SpeaksOfAnotherPerson || !ReferenceEquals(Beside(amount, Told), told.Clause)) return false;
        if (told.Clause.Start < amount.Start) return NamesOnly(owner, told.Clause.End, amount.Start);
        return amount.PaysBail && NamesOnly(owner, amount.Sentence.Start, told.Clause.End);
    }

    private static NewsClause? Beside(NewsClause amount, List<Telling> told)
    {
        var before = told.FindLast(t => t.Clause.Start < amount.Start)?.Clause;
        var after = told.Find(t => t.Clause.Start > amount.Start)?.Clause;
        return before is null || (amount.PaysBail && !before.TellsBail && after is { TellsBail: true }) ? after : before;
    }

    private bool NamesOnly(string? owner, int start, int end) => Owners.NamedBetween(start, end).All(k => k == owner)
        && !Told[0].Clause.Sentence.Clauses.Exists(c => c.Start >= start && c.End <= end && c.SpeaksOfAnotherPerson);
}
