using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal sealed class EventOwners(NewsText news, List<Mention> mentions)
{
    private readonly string _marked = Marked(news.Blanked, mentions);

    private readonly Dictionary<string, string> _shownAs = mentions.GroupBy(m => m.Key, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => (g.FirstOrDefault(m => !m.Anonymous) ?? g.First()).Name, StringComparer.Ordinal);

    public NewsText News => news;
    public List<Mention> Mentions => mentions;

    public string ShownAs(Mention actor) => _shownAs[actor.Key];

    public IEnumerable<string> NamedBetween(int start, int end) => Between(start, end).Select(m => m.Key).Distinct(StringComparer.Ordinal);

    public IEnumerable<Telling> In(NewsSentence sentence)
    {
        Telling? last = null;
        return sentence.Clauses.SelectMany(c => c.Triggers, (clause, trigger) => last = Told(clause, trigger, last));
    }

    private Telling Told(NewsClause clause, EventTrigger trigger, Telling? last)
    {
        var (owners, basis) = Owners(clause, trigger, last);
        return new(clause, trigger, owners, clause.Certainty(trigger), basis);
    }

    public PersonStanding Standing(Mention person) => _marked[person.At] switch
    {
        OwnerForms.Named or OwnerForms.NameGoesOn => PersonStanding.MayOwn,
        OwnerForms.Bystander => PersonStanding.Bystander,
        OwnerForms.Unsettled => PersonStanding.Unsettled,
        _ => PersonStanding.Quoted,
    };

    public NewsActorBlank? Blank(Telling told)
    {
        if (told.Owners.Count > 0) return null;
        var (clause, sentence, trigger) = (told.Clause, told.Clause.Sentence, told.Trigger);
        var (before, after) = (_marked[sentence.Start..(clause.Start + trigger.At)], _marked[(clause.Start + trigger.End)..sentence.Clauses[^1].End]);
        var impersonal = OwnerForms.Impersonal().IsMatch(before + OwnerForms.Procedure + after);
        return impersonal ? NewsActorBlank.NotNamed : NewsActorBlank.Unresolved;
    }

    private (List<Mention> Whose, OwnerBasis Basis) Owners(NewsClause clause, EventTrigger trigger, Telling? last)
    {
        var (at, end) = (clause.Start + trigger.At, clause.Start + trigger.End);
        if (_marked.AsSpan(clause.Start, trigger.At).Contains(OwnerForms.Named)) return (Whose(Before(trigger.Type), clause.Start, at), OwnerBasis.NameBefore);
        var after = TakesPerson(trigger.Type) && _marked.AsSpan(end, clause.End - end).Contains(OwnerForms.Named) ? Whose(OwnerForms.Object(), end, clause.End) : [];
        if (after.Count > 0) return (after, OwnerBasis.NameAfter);
        if (last is { Owners.Count: 0 } && IsDoneToSomebody(last.Trigger.Type)) return ([], OwnerBasis.StepOfSomebodyUnread);
        if (!OwnerForms.Subjectless().IsMatch(_marked[clause.Start..at] + OwnerForms.Procedure + _marked[end..clause.End])) return ([], OwnerBasis.NoForm);
        return OwnersBefore(clause, last);
    }

    private (List<Mention> Whose, OwnerBasis Basis) OwnersBefore(NewsClause clause, Telling? last)
    {
        var since = last is { Owners.Count: > 0 } ? last.Clause.Start + last.Trigger.End : clause.Sentence.Start;
        var from = Between(since, clause.Start).LastOrDefault() is { } latest ? latest.At + latest.Length : since;
        if (OwnerForms.SomebodyElse().IsMatch(news.Blanked.AsSpan(from, Math.Max(0, clause.Start - from)))) return ([], OwnerBasis.SomebodyElseBetween);
        return People(since, clause.Start) switch
        {
            [] => last is { Owners.Count: > 0 } ? (last.Owners, OwnerBasis.StepBefore) : ([], OwnerBasis.NobodyBefore),
            [var only] when CanOwn(only) => ([only], OwnerBasis.OnlyPersonBefore),
            _ => ([], OwnerBasis.NotOnePersonBefore),
        };
    }

    private static bool IsDoneToSomebody(NewsEventType type) => type is not (NewsEventType.Investigation or NewsEventType.Search or NewsEventType.Questioning
        or NewsEventType.AssetRestraint or NewsEventType.Appeal or NewsEventType.Confiscation or NewsEventType.Fine);

    private static Regex Before(NewsEventType type) => type switch
    {
        NewsEventType.Questioning or NewsEventType.Detention or NewsEventType.Bail or NewsEventType.Conviction or NewsEventType.Acquittal or NewsEventType.Fine
            or NewsEventType.WantedNotice or NewsEventType.Appeal => OwnerForms.Subject(),
        _ => OwnerForms.Affected(),
    };

    private static bool TakesPerson(NewsEventType type) => type is not (NewsEventType.Search or NewsEventType.AssetRestraint or NewsEventType.Appeal);

    private List<Mention> Whose(Regex form, int start, int end) =>
        form.Match(_marked[start..end]).Groups["who"] is { Success: true } who ? People(start + who.Index, start + who.Index + who.Length).FindAll(CanOwn) : [];

    private bool CanOwn(Mention person) => Standing(person) == PersonStanding.MayOwn;

    private List<Mention> People(int start, int end) => [.. Between(start, end).DistinctBy(m => m.Key, StringComparer.Ordinal)];

    public IEnumerable<Mention> Between(int start, int end) => mentions.Skip(FirstAtOrAfter(start)).TakeWhile(m => m.At < end);

    private int FirstAtOrAfter(int at)
    {
        int lo = 0, hi = mentions.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            (lo, hi) = mentions[mid].At < at ? (mid + 1, hi) : (lo, mid);
        }
        return lo;
    }

    private static string Marked(string text, List<Mention> mentions)
    {
        var marked = text.ToCharArray();
        var sure = mentions.Where(m => m.Anonymous || m.Match != NewsMatch.OtherPerson || NameCandidates.SurelyEnds(text, m.At, m.At + m.Length))
            .Select(m => m.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var m in mentions) Mark(marked, m, sure.Contains(m.Key) ? OwnerForms.Named : OwnerForms.Unsettled);
        var read = OwnerForms.Unread().Replace(new string(marked), m => new string(OwnerForms.Unsettled, m.Length));
        return OwnerForms.Speaker().Replace(read, m => new string(OwnerForms.Bystander, m.Length));
    }

    private static void Mark(char[] marked, Mention mention, char person)
    {
        if (char.IsWhiteSpace(marked[mention.At])) return;
        var mark = mention.IsBystander ? OwnerForms.Bystander : person;
        var start = Math.Max(0, mention.At - (mention.Role?.Length ?? 0));
        var whole = marked.AsSpan(start, mention.At + mention.Length - start);
        whole.Fill(mark == OwnerForms.Named ? OwnerForms.NameGoesOn : mark);
        whole[0] = mark;
    }
}
