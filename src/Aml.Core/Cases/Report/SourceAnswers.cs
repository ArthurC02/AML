using Aml.Core.Cases.Explanation;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.Cases.Explanation.SummarySentences;
using static Aml.Core.Cases.Report.SourceAnswerWords;

namespace Aml.Core.Cases.Report;

internal static class SourceAnswers
{
    private const int MaxNotes = 2000;

    private static readonly string[] GovernmentHosts = [".gov.tw", ".gov", ".gov.cn", ".gov.hk", ".gov.uk", ".gov.sg", ".go.jp", ".gov.vn"];

    private static readonly string[] OfficialPublishers = ["法院", "檢察署", "地檢署", "檢察院", "調查局", "警察局", "刑事局", "廉政署", "金管會", "金融監督管理委員會"];

    private static readonly string[] OpenPostingHosts = [.. new[]
    {
        "ptt.cc", "dcard.tw", "mobile01.com", "gamer.com.tw", "eyny.com", "komica.org", "lihkg.com", "reddit.com", "tieba.baidu.com", "zhihu.com", "weibo.com",
        "facebook.com", "instagram.com", "threads.net", "threads.com", "x.com", "twitter.com", "youtube.com", "tiktok.com", "plurk.com", "pixnet.net", "blogspot.com",
    }.SelectMany(host => new[] { host, "." + host })];

    private static readonly string[] OpenPostingNames = ["PTT", "Dcard", "Mobile01", "論壇", "臉書", "Facebook"];

    public static IEnumerable<ReviewBlock> Of(AlertExplanation alert, CaseAnalysis analysis) =>
        alert.Sources.Select(source => new CitedSource(alert, source)).Where(source => !source.IsReadUnderAnother).Select((source, i) => Block(i + 1, source, analysis));

    private static ReviewBlock Block(int number, CitedSource source, CaseAnalysis analysis) => new(SourceAnswerWords.Block(number), "1C",
    [
        new("P17", SourceName, $"{source.Cites} {Name(source)}"),
        new("P18", Traceable, Origin(source.IsProfileNotes ? Notes : source.Medium(), Trace(source))),
        new("P19", SourceAnswerWords.Quoted, Quoted(source, analysis)),
        new("P20", SourceAnswerWords.Related, Related(source)),
        new("P21", Trusted, Kind(source)),
        new("P22", NothingInvented, Sentence(JoinParts([Address(source.Source.Url), source.Reached(analysis), QuoteCount(source.IsProfileNotes ? 1 : QuotesOf(source).Count)]))),
    ]);

    private static string Name(CitedSource source)
    {
        if (source.IsProfileNotes) return Notes;
        if (source.Digest is null) return source.Source.Name;
        if (source.Alert.ProfileKey.IsJudgment) return Judgment(source.Source.Id);
        return Titled(source.Medium(), OrMissing(source.Title, NoTitle));
    }

    private static string Trace(CitedSource source)
    {
        if (source.IsProfileNotes) return TraceByList(source.Alert.ProfileKey.ToString());
        if (source.Canonical is not null) return TraceByUrl(source.Digest is not null);
        return source.Digest is not null ? TraceByText(source.Source.Id) : NoTrace;
    }

    private static List<string> QuotesOf(CitedSource source) =>
        source.Digest is { } digest && !source.Alert.ProfileKey.IsDocumentFirm ? new ToldNews(digest).Quotes() : [];

    private static string Quoted(CitedSource source, CaseAnalysis analysis)
    {
        if (source.IsProfileNotes) return NotesOf(source, analysis);
        if (source.Digest is null) return NothingQuoted;
        if (source.Alert.ProfileKey.IsDocumentFirm) return FirmQuotesNothing;
        if (source.Digest.NotRead is { } unread) return UnreadQuotesNothing(unread);
        return QuotesOf(source) is { Count: > 0 } quotes ? Quotes(quotes) : NoSentence;
    }

    private static string NotesOf(CitedSource source, CaseAnalysis analysis)
    {
        var notes = analysis.Alerts.First(a => a.Profile.ProfileKey == source.Alert.ProfileKey).Profile.Notes!.Raw;
        return Opening(TextCharacters.Head(notes, MaxNotes), whole: notes.Length <= MaxNotes);
    }

    private static string Related(CitedSource source)
    {
        var alert = source.Alert;
        if (source.IsProfileNotes) return OfTheList(alert.ProfileName, alert.ProfileKey.ToString());
        if (source.Digest is not { } digest) return ListedFor(alert.ProfileName);
        if (alert.ProfileKey.IsDocumentFirm) return FirmOnDocument(alert.ProfileName);
        if (digest.NotRead is { } unread) return UnreadNamesUnknown(unread);
        if (digest.People.FirstOrDefault(p => p.Match == NewsMatch.ProfileName) is { } person) return Names(person.Name, person.Mentions) + Told(digest);
        return digest.People.Where(p => p.Match == NewsMatch.ProfileSurname).Select(p => p.Name).ToList() is { Count: > 0 } forms ? SurnameOnly(forms) : NamesNobody;
    }

    private static string Told(NewsDigest digest)
    {
        if (digest.Events.Count == 0) return TellsNoEvent;
        if (digest.Events.Any(e => e.ActorMatch == NewsMatch.ProfileName)) return TellsOfPerson;
        return digest.Events.Any(e => e.ActorBlank == NewsActorBlank.Unresolved) ? TellsOfNobodySettled : TellsOfOthers;
    }

    private static string Kind(CitedSource source)
    {
        if (source.IsProfileNotes) return ListProvider;
        if (source.Digest is not null && source.Alert.ProfileKey.IsJudgment) return Court;
        if (source.Canonical is { } url && PageHosts.Allowed(url, GovernmentHosts)) return Government(source.Host);
        var medium = source.Medium();
        if (source.Host is null && OfficialPublishers.Any(medium.EndsWith)) return OfficialPublisher(medium);
        if (source.Canonical is { } address ? PageHosts.Allowed(address, OpenPostingHosts) : OpenPostingNames.Any(name => medium.Contains(name, StringComparison.OrdinalIgnoreCase))) return OpenPosting(medium);
        return source.Host is null && medium == NoPublisher ? PublisherUnknown : Credible(medium);
    }
}
