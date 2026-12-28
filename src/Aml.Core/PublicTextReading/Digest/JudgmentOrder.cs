using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Rules;
using Aml.Core.PublicTextReading.Stages.Wording;

namespace Aml.Core.PublicTextReading.Digest;

internal sealed partial class JudgmentOrder
{
    private const string RulingBelow = "原判決";

    private readonly EventOwners _owners;
    private readonly List<Named> _people;
    private readonly int _from, _to;
    private readonly string? _court, _date;

    public JudgmentOrder(RulingText ruling, EventOwners owners)
    {
        _owners = owners;
        var text = owners.News.Text;
        _people = [.. owners.Mentions.Where(m => !m.Anonymous).GroupBy(m => m.Key, StringComparer.Ordinal).Select(g => new Named(g.First(), Forms(text, g), ruling))];
        var (lines, (first, end)) = (text.Split(['\n']).ToList(), ruling.OrderLines);
        (_from, _to) = (lines.Take(first).Sum(l => l.Read.Length + 1), lines.Take(end).Sum(l => l.Read.Length + 1));
        var written = lines.ConvertAll(l => l.WithoutWhiteSpace());
        _court = written.Take(first).Select(l => Cut(l, CourtLine())).FirstOrDefault(c => c is not null);
        _date = written.Take(first).Select(l => Cut(l, DateLine())).FirstOrDefault(d => d is not null) ?? Signed([.. written.Skip(end).Where(l => l.Read.Length > 0)]);
    }

    public IEnumerable<PlacedEvent> Over(List<PlacedEvent> told)
    {
        var ordered = _owners.News.Sentences().Where(s => s.Start >= _from && s.Start < _to).SelectMany(Decided).ToList();
        var places = ordered.Select(o => o.At).ToHashSet();
        var charges = ordered.Exists(o => o.Event.Actor is not null) ? told.FindAll(t => t.At < _from && IsUnsettledIndictment(t.Event)) : [];
        var sentenced = ordered.Where(o => o.Event.Type == NewsEventType.Conviction).Select(o => o.Event.Actor).ToHashSet();
        var ownCharge = _people.Exists(p => p.Ruling.OnlyDefendant) ? charges.FirstOrDefault()?.Event : null;
        return ordered.Select(o => sentenced.Contains(o.Event.Actor) ? o : Charged(o, ownCharge))
            .Concat(told.Except(charges).Where(t => !(places.Contains(t.At) && t.Event.Type is NewsEventType.Conviction or NewsEventType.Acquittal))).OrderBy(t => t.At);
    }

    private static PlacedEvent Charged(PlacedEvent told, NewsEvent? charge) => told.Event is { Actor: not null, Offences.Count: 0 } && charge is not null
        ? told with { Event = told.Event with { Offences = charge.Offences, OffenceCategories = charge.OffenceCategories } } : told;

    private static bool IsUnsettledIndictment(NewsEvent told) => told is { Type: NewsEventType.Indictment, ActorBlank: NewsActorBlank.Unresolved };

    private static List<string> Forms(WrittenText text, IEnumerable<Mention> mentions) =>
        [.. mentions.Select(m => text.Read.Substring(m.At, m.Length)).Distinct(StringComparer.Ordinal)];

    private static string? Cut(WrittenText line, Regex form) => form.Match(line.Read).Groups["said"] is { Success: true } said ? line.Cut(said) : null;

    private static string? Signed(List<WrittenText> closing) =>
        closing.Zip(closing.Skip(1)).Where(l => BenchLine().IsMatch(l.Second.Read)).Select(l => Cut(l.First, SignedLine())).FirstOrDefault(d => d is not null);

    private IEnumerable<PlacedEvent> Decided(NewsSentence sentence)
    {
        var (standing, ofRulingBelow) = (RulingText.WithoutRevoked(sentence.Text.Read), sentence.Text.Read.Contains(RulingBelow, StringComparison.Ordinal));
        return Parts(sentence).Where(p => p.Whose.Count > 0 || !ofRulingBelow)
            .SelectMany(p => Outcomes(standing.Substring(p.Start, p.Length)), (p, type) => (Event: Event(type, sentence.Text.Part(p.Start, p.Length), sentence), Evidence: Evidence(p, type)))
            .SelectMany(told => Placed(told.Evidence.Owners, new(told.Event, sentence.TextStart, [told.Evidence])));

        EventEvidence Evidence((List<Mention> Whose, int Start, int Length) part, NewsEventType type) =>
            new(sentence, sentence.Start + part.Start, sentence.Start + part.Start + part.Length, type, NewsCertainty.Stated, part.Whose, OwnerBasis.CourtOrder);
    }

    private IEnumerable<PlacedEvent> Placed(List<Mention> whose, PlacedEvent told) => whose.Count == 0 ? [told]
        : whose.Select(w => told with { Event = told.Event with { Actor = _owners.ShownAs(w), ActorMatch = w.Match, ActorBlank = null } });

    private static IEnumerable<NewsEventType> Outcomes(string said)
    {
        if (RulingText.Sentences(said)) yield return NewsEventType.Conviction;
        if (RulingText.Acquits(said)) yield return NewsEventType.Acquittal;
    }

    private IEnumerable<(List<Mention> Whose, int Start, int Length)> Parts(NewsSentence sentence)
    {
        var text = sentence.Text.Read;
        var parts = SentenceText.Spans(text, SentenceText.ClauseEnds).Select(c => (c.Start, Said: text.Substring(c.Start, c.Length)))
            .Select(c => (c.Start, c.Said, Subjects: _people.FindAll(p => p.IsSubject(c.Said, _owners.NamedBetween(sentence.Start + c.Start, sentence.Start + c.Start + c.Said.Length)))))
            .Where(c => c.Start == 0 || c.Subjects.Count > 0 || SomebodyElse().IsMatch(c.Said)).ToList();
        return parts.Select((p, i) => (p.Subjects.Where(s => s.Ruling.Defendant).Select(s => s.Who).ToList(), p.Start, (i + 1 < parts.Count ? parts[i + 1].Start : text.Length) - p.Start));
    }

    private NewsEvent Event(NewsEventType type, WrittenText said, NewsSentence sentence)
    {
        var sentenced = type == NewsEventType.Conviction;
        var ofAnotherPart = !sentenced && RulingText.Sentences(said.Read);
        var listed = ofAnotherPart ? [] : OffenceWords.Read(said);
        var named = ofAnotherPart ? [] : Offence().Matches(said.Read).Select(o => said.Cut(o.Groups["said"])).Distinct(StringComparer.Ordinal).ToList();
        return new NewsEvent(type, NewsCertainty.Stated, NewsSource.Court, Actor: null, ActorMatch: null, NewsActorBlank.Unresolved,
            _date, EventDates.Resolve(_date, _owners.News.PublishedOn, _owners.News.LatestYear), _court,
            named.Count > 0 ? named : [.. listed.Select(o => o.Word)], [.. listed.Select(o => o.Category).OfType<string>().Distinct(StringComparer.Ordinal)], Amount: null,
            sentenced ? string.Join("，", Penalty().Matches(said.Read).Select(said.Cut)) : null, RequestedPenalty: null, Final: false, sentence.Quote);
    }

    private sealed record Named(Mention Who, List<string> Forms, RulingText Order)
    {
        public RulingText Ruling { get; } = Order.For(Forms);

        public bool IsSubject(string clause, IEnumerable<string> named) =>
            Ruling.HasPersonAsSubject(clause) && (named.Contains(Who.Key, StringComparer.Ordinal) || !Forms.Exists(f => clause.Contains(f, StringComparison.Ordinal)));
    }

    [GeneratedRegex(@"^\s*(?!\s|又犯|再犯|另犯|並犯|而犯|又共同|另?被訴|其餘|[共各均皆俱應處如犯累併緩褫免經]|分別|合併|上開|前開|未?扣案|無罪|意圖|幫助|罰金|有期徒刑|拘役|未遂|所犯).*(?:罪|刑|拘役|罰金)")]
    private static partial Regex SomebodyElse();

    [GeneratedRegex(@"(?<!所)犯(?<said>(?![罪如])[^，,。；犯]{1,60}?罪)(?=$|[，,。；、共處未])")]
    private static partial Regex Offence();

    [GeneratedRegex("(?<=處)(?:" + StageGlossary.Penalties + "|如?(?:本院)?附[表件]|如[^，,。]{0,20}所示之刑)(?:[^，,。；]|,(?=[0-9]{3}))*|(?:應執行|併科|緩刑|褫奪公權|免刑)(?:[^，,。；]|,(?=[0-9]{3}))*")]
    private static partial Regex Penalty();

    [GeneratedRegex(@"^(?<said>(?:最高|[\p{IsCJKUnifiedIdeographs}]{2,12})法院(?:[\p{IsCJKUnifiedIdeographs}]{2}分院)?)(?:[0-9]{2,3}年度[^，,。]{1,16}號)?(?:刑事|民事)?(?:簡易)?判決$")]
    private static partial Regex CourtLine();

    [GeneratedRegex("^裁判日期[:：]?(?<said>(?:民國)?[0-9]{2,3}年[0-9]{1,2}月[0-9]{1,2}日)$")]
    private static partial Regex DateLine();

    [GeneratedRegex("^中華(?<said>民國[0-9]{2,3}年[0-9]{1,2}月[0-9]{1,2}日)$")]
    private static partial Regex SignedLine();

    [GeneratedRegex(@"^(?:(?:刑事|民事)[\p{IsCJKUnifiedIdeographs}]{0,8}庭|審判長|法官)")]
    private static partial Regex BenchLine();
}
