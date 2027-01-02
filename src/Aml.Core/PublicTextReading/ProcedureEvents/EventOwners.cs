using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Sentences;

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
        return sentence.Clauses.SelectMany(c => c.Triggers, (clause, trigger) => last = Tell(clause, trigger, last));
    }

    public Telling Tell(NewsClause clause, EventTrigger trigger, Telling? last)
    {
        var told = new Telling(clause, trigger, Owners(clause, trigger, last), clause.Certainty(trigger));
        if (told.Certainty == NewsCertainty.Stated && FineAdded(clause, trigger) is { Success: true } added) told = told with { Certainty = OfTheSentence(clause, last, added.Groups["anew"].Success) };
        if (IsAskedFor(told)) told = told with { Certainty = NewsCertainty.Requested };
        if (told.Owners.Count == 0 && !IsDoneToSomebody(trigger.Type)) return told with { LastPerson = last?.LastPerson, AfterAnothers = last is { AfterAnothers: true } };
        var refused = (trigger.Type, told.Certainty) == (NewsEventType.Detention, NewsCertainty.Negated);
        return told with
        {
            LastPerson = (told.Whose, clause.Start + trigger.End, clause),
            AfterAnothers = !refused && last is { LastPerson: { } person } && (last.AfterAnothers || person.Whose != told.Whose),
        };
    }

    private bool IsAskedFor(Telling told) => told is { Certainty: NewsCertainty.Stated, Trigger.Type: NewsEventType.Acquittal } && !told.Trigger.Word.StartsWith('獲')
        && OwnerForms.AskedToOverturn().IsMatch(news.Blanked.AsSpan(told.Clause.Sentence.Start, told.At - told.Clause.Sentence.Start));

    public string Marked(NewsClause clause) => _marked[clause.Start..clause.End];

    public NewsActorBlank? Blank(Telling told)
    {
        if (told.Owners.Count > 0) return null;
        var (clause, sentence, trigger) = (told.Clause, told.Clause.Sentence, told.Trigger);
        var (before, after) = (_marked[sentence.Start..(clause.Start + trigger.At)], _marked[(clause.Start + trigger.End)..sentence.Clauses[^1].End]);
        var impersonal = OwnerForms.Impersonal().IsMatch(before + OwnerForms.Procedure + after);
        return impersonal ? NewsActorBlank.NotNamed : NewsActorBlank.Unresolved;
    }

    private List<Mention> Owners(NewsClause clause, EventTrigger trigger, Telling? last)
    {
        var (at, end) = (clause.Start + trigger.At, clause.Start + trigger.End);
        if ((trigger.OfCustody || trigger.Type == NewsEventType.Conviction) && OwnerForms.SentencesAll(_marked[clause.Sentence.Start..at], news.Blanked[clause.Sentence.Start..at])) return People(clause.Sentence.Start, at).FindAll(CanOwn);
        if (Whose(OwnerForms.Ruled(), at, end) is { Count: > 0 } ruled) return ruled;
        if (_marked.AsSpan(at, end - at).ContainsAnyInRange(OwnerForms.Named, OwnerForms.Unsettled)) return [];
        var nobodys = trigger.Type == NewsEventType.Bail && !IsNamedFor(clause, at, last) && (last is { AfterAnothers: true } || !StaysWithTheMatter(clause, at, last));
        if (_marked.AsSpan(clause.Start, trigger.At).Contains(OwnerForms.Named)) return nobodys ? [] : Whose(Before(trigger.Type), clause.Start, at);
        var after = After(trigger.Type) is { } form && _marked.AsSpan(end, clause.End - end).Contains(OwnerForms.Named) ? Whose(form, end, clause.End) : [];
        if (after.Count > 0) return after;
        if (last is { Owners.Count: 0 } && IsDoneToSomebody(last.Trigger.Type)) return [];
        var before = _marked[clause.Start..at];
        if (IsFinedToo(clause, trigger, last)) return last!.Owners;
        var paid = trigger.Type == NewsEventType.Bail && before.EndsWith('元') && OwnerForms.SameMatter().IsMatch(before);
        if (nobodys || !(paid || OwnerForms.Subjectless().IsMatch(before + OwnerForms.Procedure + _marked[end..clause.End]))) return [];
        var added = FineAdded(clause, trigger);
        var (each, laid) = (added.Groups["each"].Success, added.Groups["laid"].Success);
        var toNoSentence = last is null ? laid : last.Trigger.Type != NewsEventType.Conviction;
        return added.Success && (toNoSentence || OwnerForms.OtherCase().IsMatch(before) || (!each && IsOfSeveral(clause, last))) ? [] : OwnersBefore(clause, last, each);
    }

    private bool IsFinedToo(NewsClause clause, EventTrigger trigger, Telling? last) =>
        trigger.Type == NewsEventType.Fine && last is { Trigger.Type: NewsEventType.Conviction, Certainty: NewsCertainty.Stated, Owners.Count: 1 } && !IsOfSeveral(clause, last)
        && OwnerForms.BareFine().IsMatch(_marked[last.End..(clause.Start + trigger.At)] + OwnerForms.Procedure + _marked[(clause.Start + trigger.End)..clause.End]);

    private bool IsOfSeveral(NewsClause clause, Telling? last)
    {
        if (last is { Owners.Count: > 1 }) return true;
        var named = last is not null && Marked(last.Clause) is var sentenced && sentenced.Contains(OwnerForms.Named) ? sentenced : _marked[clause.Sentence.Start..clause.Start];
        return OwnerForms.Several().IsMatch(named);
    }

    private static Match FineAdded(NewsClause clause, EventTrigger trigger) =>
        trigger.Type == NewsEventType.Fine ? OwnerForms.AddedPenalty().Match(clause.Read[..trigger.At]) : Match.Empty;

    private NewsCertainty OfTheSentence(NewsClause clause, Telling? last, bool anew)
    {
        if (last?.Trigger.Type == NewsEventType.Conviction) return anew && last.Certainty == NewsCertainty.Negated ? NewsCertainty.Stated : last.Certainty;
        return OwnerForms.Demanded().IsMatch(news.Blanked.AsSpan(clause.Sentence.Start, clause.Start - clause.Sentence.Start)) ? NewsCertainty.Requested : NewsCertainty.Stated;
    }

    private bool IsNamedFor(NewsClause clause, int at, Telling? last)
    {
        var (whose, end) = last?.LastPerson is { } step && step.End > clause.Start ? (step.Whose, step.End) : (null, clause.Start);
        return Between(end, at).Any(p => CanOwn(p) && p.Key != whose);
    }

    private bool StaysWithTheMatter(NewsClause clause, int at, Telling? last)
    {
        var step = last?.LastPerson;
        var named = Between(step?.End ?? clause.Sentence.Start, at).LastOrDefault(CanOwn);
        if (named is null && step is null) return true;
        if (named is not null && step is { } told && !told.Whose.Split('|').Contains(named.Key, StringComparer.Ordinal)) return false;
        var from = named is null ? step!.Value.End : named.At + named.Length;
        if (from > clause.Start) return OwnerForms.SameMatter().IsMatch(_marked.AsSpan(from, at - from));
        var rest = from <= step?.Clause.End ? step.Value.Clause.End : _marked.IndexOfAny(SentenceText.ClauseEnds, from);
        var leaves = step is null ? OwnerForms.OtherCase() : OwnerForms.NotSurelyThisCase();
        return !leaves.IsMatch(_marked.AsSpan(from, rest - from))
            && !OwnerForms.NotSurelyThisCase().IsMatch(_marked.AsSpan(clause.Start, at - clause.Start))
            && OwnerForms.SameMatter().IsMatch(_marked.AsSpan(rest, clause.Start - rest));
    }

    private List<Mention> OwnersBefore(NewsClause clause, Telling? last, bool each)
    {
        var since = last is { Owners.Count: > 0 } ? last.End : clause.Sentence.Start;
        var from = Between(since, clause.Start).LastOrDefault() is { } latest ? latest.At + latest.Length : since;
        if (OwnerForms.SomebodyElse().IsMatch(WrittenBefore(clause, from))) return [];
        if (last?.LastPerson is { } step && OwnerForms.OtherCase().IsMatch(WrittenBefore(clause, Math.Max(from, step.End)))) return [];
        return People(since, clause.Start) switch
        {
            [] => last?.Owners ?? [],
            var all when each && last is { Owners.Count: > 0 } => all.TrueForAll(p => last.Owners.Exists(o => o.Key == p.Key)) ? last.Owners : [],
            [var only] when CanOwn(only) => [only],
            _ => [],
        };
    }

    private ReadOnlySpan<char> WrittenBefore(NewsClause clause, int from) => news.Blanked.AsSpan(from, Math.Max(0, clause.Start - from));

    private static bool IsDoneToSomebody(NewsEventType type) => type is not (NewsEventType.Investigation or NewsEventType.Search or NewsEventType.Questioning
        or NewsEventType.AssetRestraint or NewsEventType.Appeal or NewsEventType.Confiscation or NewsEventType.Fine);

    private static Regex Before(NewsEventType type) => type switch
    {
        NewsEventType.Questioning or NewsEventType.Detention or NewsEventType.Bail or NewsEventType.Conviction or NewsEventType.Acquittal or NewsEventType.Fine
            or NewsEventType.WantedNotice or NewsEventType.Appeal => OwnerForms.Subject(),
        _ => OwnerForms.Affected(),
    };

    private static Regex? After(NewsEventType type) => type switch
    {
        NewsEventType.Search or NewsEventType.AssetRestraint or NewsEventType.Appeal => null,
        NewsEventType.Conviction => OwnerForms.Sentenced(),
        _ => OwnerForms.Object(),
    };

    private List<Mention> Whose(Regex form, int start, int end) =>
        form.Match(_marked[start..end]).Groups["who"] is { Success: true } who ? People(start + who.Index, start + who.Index + who.Length).FindAll(CanOwn) : [];

    private bool CanOwn(Mention person) => _marked[person.At] is OwnerForms.Named or OwnerForms.NameGoesOn;

    private List<Mention> People(int start, int end) => [.. Between(start, end).DistinctBy(m => m.Key, StringComparer.Ordinal)];

    private IEnumerable<Mention> Between(int start, int end) => mentions.Skip(FirstAtOrAfter(start)).TakeWhile(m => m.At < end);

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
        foreach (var m in mentions) Mark(marked, m, sure.Contains(m.Key) && !OwnerForms.NamesFirm().IsMatch(text, m.At + m.Length) ? OwnerForms.Named : OwnerForms.Unsettled);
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
