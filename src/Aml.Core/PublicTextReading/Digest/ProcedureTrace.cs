using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;

namespace Aml.Core.PublicTextReading.Digest;

internal enum OwnerPath { Unresolved, Direct, Alias, Group }

internal enum CandidateStanding { Owner, AnotherIsTheOwner, NoFormNamesOne, Bystander, NameNotSettled, NotRecognised }

internal enum DigestStanding { Kept, Dropped, WordNotRead }

internal sealed record SourcePlace(string Text, int Start, int End);

internal sealed record CandidateOwner(string Name, SourcePlace Written, CandidateStanding Standing);

internal sealed record ProcedureOccurrence(NewsEventType Type, ProcedureState State, NewsCertainty Certainty, SourcePlace Trigger)
{
    public required IReadOnlyList<SourcePlace> StateWords { get; init; }
    public required SourcePlace? Time { get; init; }
    public required OwnerPath Path { get; init; }
    public required NewsActorBlank? Blank { get; init; }
    public required IReadOnlyList<CandidateOwner> Candidates { get; init; }
    public required DigestStanding Digest { get; init; }
    public required SourcePlace Clause { get; init; }
    public required IReadOnlyList<int> Rows { get; init; }
}

internal sealed partial class ProcedureTrace
{
    private readonly NewsText _news;
    private readonly EventOwners _owners;
    private readonly List<PlacedEvent> _digest;
    private readonly IReadOnlyList<string> _known;

    private ProcedureTrace(NewsText news, List<string> names, IReadOnlyList<string> known)
    {
        _news = news;
        _owners = NewsDigests.Owned(news, names).Owners;
        _digest = NewsDigests.Build(news, names).Events;
        _known = known;
    }

    public static IReadOnlyList<ProcedureOccurrence> Of(NewsText news, IReadOnlyList<string> profileNames, params IReadOnlyList<string> known)
    {
        var trace = new ProcedureTrace(news, [.. SentenceText.SearchedNames(profileNames)], [.. known.Select(WrittenText.ForCues).Where(n => n.Length > 0)]);
        return [.. trace._owners.News.Sentences().SelectMany(trace.In)];
    }

    private IEnumerable<ProcedureOccurrence> In(NewsSentence sentence)
    {
        var read = _owners.In(sentence).ToList();
        var unread = sentence.Clauses.SelectMany(c => UnreadWord().Matches(c.Read),
            (c, m) => _owners.Tell(c, new(NewsEventType.Detention, m), read.LastOrDefault(t => t.At < c.Start + m.Index)));
        var told = read.Concat(unread).OrderBy(t => t.At).ToList();
        return told.Select((t, i) => Occurrence(t, new(t, Marked(t.Clause), Part(t, told.ElementAtOrDefault(i - 1), told.ElementAtOrDefault(i + 1))), read.Contains(t)));
    }

    private string Marked(NewsClause clause) => _known.Aggregate(_owners.Marked(clause), (text, name) => text.Replace(name, new string(OwnerForms.Unsettled, name.Length), StringComparison.Ordinal));

    private static (int From, int To) Part(Telling told, Telling? before, Telling? after)
    {
        var clause = told.Clause.Read;
        int Parted(int from, int to, int otherwise) => StateForms.NextStep().Match(clause[from..to]) is { Success: true } next ? from + next.Index : otherwise;
        return (before?.Clause == told.Clause ? Parted(before.Trigger.End, told.Trigger.At, before.Trigger.End) : 0,
            after?.Clause == told.Clause ? Parted(told.Trigger.End, after.Trigger.At, after.Trigger.At) : clause.Length);
    }

    private ProcedureOccurrence Occurrence(Telling told, SaidState said, bool read) =>
        new(told.Trigger.Type, said.State, told.Certainty, Step(told))
        {
            StateWords = [.. said.Words.Select(w => Place(told.Clause.Start + w.Index, w.Length))],
            Time = Time(told),
            Path = told.Owners switch { [] => OwnerPath.Unresolved, [{ Anonymous: true }] => OwnerPath.Alias, [_] => OwnerPath.Direct, _ => OwnerPath.Group },
            Blank = _owners.Blank(told),
            Candidates = [.. Candidates(told)],
            Digest = read ? Kept(told) : DigestStanding.WordNotRead,
            Clause = Place(told.Clause.Start, told.Clause.End - told.Clause.Start),
            Rows = [.. _digest.Index().Where(row => row.Item.Event.Type == told.Trigger.Type && row.Item.Steps.Contains(told.At)).Select(row => row.Index)],
        };

    private SourcePlace Step(Telling told)
    {
        Capture step = told.Trigger.Match.Groups["step"] is { Success: true } word ? word : told.Trigger.Match;
        return Place(told.Clause.Start + step.Index, step.Length);
    }

    private SourcePlace Place(int at, int length) => new(_news.Text.Written.Substring(at, length), at, at + length);

    private SourcePlace? Time(Telling told)
    {
        var (written, clause) = (_news.Text.Written, told.Clause);
        if (clause.Dated(told.Trigger).Date is not { } date) return SameDay().Match(clause.Read) is { Success: true } day ? Place(clause.Start + day.Index, day.Length) : null;
        var at = written.IndexOf(date, clause.Start, clause.End - clause.Start, StringComparison.Ordinal);
        return Place(at >= 0 ? at : written.LastIndexOf(date, clause.Start, StringComparison.Ordinal), date.Length);
    }

    private DigestStanding Kept(Telling told)
    {
        var key = (told.Clause.Sentence.TextStart, told.Trigger.Type, told.Certainty);
        var actors = _digest.FindAll(e => (e.At, e.Event.Type, e.Event.Certainty) == key).ConvertAll(e => e.Event.Actor);
        var wanted = told.Owners.Select(o => (string?)_owners.ShownAs(o)).DefaultIfEmpty(null);
        return wanted.All(actors.Contains) ? DigestStanding.Kept : DigestStanding.Dropped;
    }

    private IEnumerable<CandidateOwner> Candidates(Telling told)
    {
        var (start, end) = (told.Clause.Sentence.Start, told.Clause.Sentence.Clauses[^1].End);
        var named = _owners.Mentions.FindAll(m => m.At >= start && m.At < end);
        var shown = named.GroupBy(m => m.Key, StringComparer.Ordinal).Select(g => told.Owners.Find(o => o.Key == g.Key) ?? g.First());
        var unseen = _known.SelectMany(name => NameOccurrences.Of(_news.Text.Read[start..end], name).Take(1), (name, at) => Place(start + at, name.Length))
            .Where(p => !named.Exists(m => m.At < p.End && p.Start < m.At + m.Length));
        return shown.Select(m => new CandidateOwner(_owners.ShownAs(m), Place(m.At, m.Length), Standing(told, m)))
            .Concat(unseen.Select(p => new CandidateOwner(p.Text, p, CandidateStanding.NotRecognised))).OrderBy(c => c.Written.Start);
    }

    private CandidateStanding Standing(Telling told, Mention person) => _owners.MarkOf(person) switch
    {
        _ when told.Owners.Contains(person) => CandidateStanding.Owner,
        OwnerForms.Bystander => CandidateStanding.Bystander,
        OwnerForms.Unsettled => CandidateStanding.NameNotSettled,
        _ when told.Owners.Count > 0 => CandidateStanding.AnotherIsTheOwner,
        _ => CandidateStanding.NoFormNamesOne,
    };

    private const string SameDayWords = StateForms.SameDayWords;

    [GeneratedRegex(SameDayWords)]
    private static partial Regex SameDay();

    [GeneratedRegex($"(?:{SameDayWords})?(?<step>裁押|送押)")]
    private static partial Regex UnreadWord();
}
