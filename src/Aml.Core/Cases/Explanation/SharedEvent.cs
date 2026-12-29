using System.ComponentModel;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.Cases.Explanation;

public sealed record EventReport(
    [property: Description("警示編號")] int AlertNumber,
    [property: Description("該警示的新聞引用編號（S#）")] string SourceRef,
    [property: Description("來源編號；不同警示引用同一則時相同")] string SourceId);

public sealed record SharedEvent(
    [property: Description("事件類型，見 /api/v1/codes")] NewsEventType Type,
    [property: Description("STATED：報導陳述；REQUESTED：僅聲請、非裁定")] NewsCertainty Certainty,
    [property: Description("當事人，照第一個來源所寫")][property: Sensitivity(Sensitivity.Personal)] string Actor,
    [property: Description("事件日期；各來源沒有寫明或換算後不同（只有轉載會如此）時為 null")] PartialDate? Date,
    [property: Description("各來源在事件同句所載、彼此相同的罪名類別（RISK_CATEGORY），不表示是當事人的罪名；罪名沒有類別時為罪名原文，沒有寫罪名時為空")] IReadOnlyList<string> Offences,
    [property: Description("報導此事件的來源，最可靠的在前：名單附加新聞與依網址讀取的新聞、裁判書、網頁搜尋")] IReadOnlyList<EventReport> Reports)
{
    private const int ReprintedLetters = 20;

    private sealed record ReportedEvent(NewsEvent Event, EventReport Report, string Article, string? Judgment, string? Sentence);

    [Description("true：各來源寫到此事件的原句完全相同，應為轉載，不是各自查證的報導")]
    public bool Reprinted { get; init; }

    public static IReadOnlyList<SharedEvent>? Among(CaseInput input, IReadOnlyList<AlertExplanation> alerts)
    {
        var groups = alerts.OrderBy(alert => RetrievalOrder(input, alert)).SelectMany(ReportedEvents).GroupBy(keyed => keyed.Key, keyed => keyed.Reported)
            .Where(AreOneEvent).Select(group => group.Distinct().ToList()).ToList();
        var sharedEvents = groups.Where((group, i) => !groups.Where((other, j) => (other.Count > group.Count || (other.Count == group.Count && j < i)) && !group.Except(other).Any()).Any())
            .Select(Of).OrderBy(shared => shared.Date?.EarliestDay ?? DateOnly.MaxValue).ToList();
        return sharedEvents.Count == 0 ? null : sharedEvents;
    }

    private static bool AreOneEvent(IEnumerable<ReportedEvent> group) =>
        Differ(group.Select(reported => reported.Report.SourceId)) && Differ(group.Select(reported => reported.Article))
        && !Differ(group.Select(reported => reported.Event.Agency).OfType<string>()) && !Differ(group.Select(reported => reported.Judgment).OfType<string>());

    private static SharedEvent Of(List<ReportedEvent> group)
    {
        var first = group[0].Event;
        var date = group.TrueForAll(reported => reported.Event.DateValue == first.DateValue) ? first.DateValue : null;
        return new(first.Type, first.Certainty, first.Actor!, date, OffencesOf(first), [.. group.Select(reported => reported.Report).Distinct()])
        {
            Reprinted = group.TrueForAll(reported => reported.Sentence is { } sentence && sentence == group[0].Sentence),
        };
    }

    private static bool Differ(IEnumerable<string> values) => values.Distinct().Skip(1).Any();

    private static int RetrievalOrder(CaseInput input, AlertExplanation alert) => (input.DocumentOf(alert.ProfileKey) is { } document ? input.RetrievalOf(document) : RetrievalMode.SourcePage) switch
    {
        RetrievalMode.SourceJudgment => 1,
        RetrievalMode.SourceSearch => 2,
        _ => 0,
    };

    private static IReadOnlyList<string> OffencesOf(NewsEvent newsEvent) => newsEvent.OffenceCategories.Count > 0 ? newsEvent.OffenceCategories : newsEvent.Offences;

    private static IEnumerable<((string PersonKey, NewsEventType Type, NewsCertainty Certainty, string Basis) Key, ReportedEvent Reported)> ReportedEvents(AlertExplanation alert) =>
        from digest in alert.NewsDigests
        let source = alert.Sources.First(source => source.Ref == digest.SourceRef)
        let report = new EventReport(alert.AlertNumber, digest.SourceRef, source.Id)
        from newsEvent in digest.Events.Where(newsEvent => newsEvent is { IsOfThePerson: true, Certainty: NewsCertainty.Stated or NewsCertainty.Requested })
        let isJudgment = alert.ProfileKey.IsJudgment
        let sentence = isJudgment ? null : SentenceNaming(newsEvent.Actor!, LettersOf(newsEvent.QuoteWithoutDateline))
        let reported = new ReportedEvent(newsEvent, report, PageUrl.Read(source.Url).Canonical ?? source.Id, isJudgment ? source.Id : null, sentence)
        from personKey in PersonKeys.Of([newsEvent.Actor!])
        from basis in new[] { digest.NamesAnother(newsEvent) ? null : DateAndOffences(newsEvent), sentence }.OfType<string>()
        select ((personKey, newsEvent.Type, newsEvent.Certainty, basis), reported);

    private static string? DateAndOffences(NewsEvent newsEvent) =>
        newsEvent is { DateValue.Precision: not DatePrecision.Year, Offences.Count: > 0 } ? $"{newsEvent.DateValue} {string.Join('|', OffencesOf(newsEvent).Order(StringComparer.Ordinal))}" : null;

    private static string? SentenceNaming(string actor, string sentence) =>
        sentence.Length >= ReprintedLetters && sentence.Contains(LettersOf(actor), StringComparison.Ordinal) ? sentence : null;

    private static string LettersOf(string text) => string.Concat(TextFolding.Nfkc(text).Where(char.IsLetterOrDigit));
}
