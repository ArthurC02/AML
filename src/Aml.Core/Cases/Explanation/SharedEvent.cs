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
    [property: Description("當事人，照第一個來源所寫")][property: Sensitivity(Sensitivity.Personal)] string Party,
    [property: Description("事件日期；各來源沒有寫明或換算後不同（只有轉載會如此）時為 null")] PartialDate? Date,
    [property: Description("各來源在事件同句所載、彼此相同的罪名類別（RISK_CATEGORY），不表示是當事人的罪名；罪名沒有類別時為罪名原文，沒有寫罪名時為空")] IReadOnlyList<string> Charges,
    [property: Description("報導此事件的來源，最可靠的在前：名單附加新聞與依網址讀取的新聞、裁判書、網頁搜尋")] IReadOnlyList<EventReport> Reports)
{
    private const int ReprintedLetters = 20;

    private sealed record Told(NewsEvent Event, EventReport Report, string Article, string? Judgment, string? Sentence);

    [Description("true：各來源寫到此事件的原句完全相同，應為轉載，不是各自查證的報導")]
    public bool Reprinted { get; init; }

    public static IReadOnlyList<SharedEvent>? Among(CaseInput input, IReadOnlyList<AlertExplanation> alerts)
    {
        var groups = alerts.OrderBy(alert => Precedence(input, alert)).SelectMany(Tellings).GroupBy(telling => telling.Key, telling => telling.Told)
            .Where(AreReportsOfOne).Select(same => same.Distinct().ToList()).ToList();
        var shared = groups.Where((one, i) => !groups.Where((other, j) => (other.Count > one.Count || (other.Count == one.Count && j < i)) && !one.Except(other).Any()).Any())
            .Select(Of).OrderBy(one => one.Date?.EarliestDay ?? DateOnly.MaxValue).ToList();
        return shared.Count == 0 ? null : shared;
    }

    private static bool AreReportsOfOne(IEnumerable<Told> same) =>
        Differ(same.Select(told => told.Report.SourceId)) && Differ(same.Select(told => told.Article))
        && !Differ(same.Select(told => told.Event.Agency).OfType<string>()) && !Differ(same.Select(told => told.Judgment).OfType<string>());

    private static SharedEvent Of(List<Told> same)
    {
        var first = same[0].Event;
        var date = same.TrueForAll(told => told.Event.DateValue == first.DateValue) ? first.DateValue : null;
        return new(first.Type, first.Certainty, first.Actor!, date, ChargesOf(first), [.. same.Select(told => told.Report).Distinct()]) { Reprinted = same.TrueForAll(told => told.Sentence is { } sentence && sentence == same[0].Sentence) };
    }

    private static bool Differ(IEnumerable<string> values) => values.Distinct().Skip(1).Any();

    private static int Precedence(CaseInput input, AlertExplanation alert) => (input.DocumentOf(alert.ProfileKey) is { } document ? input.RetrievalOf(document) : RetrievalMode.SourcePage) switch
    {
        RetrievalMode.SourceJudgment => 1,
        RetrievalMode.SourceSearch => 2,
        _ => 0,
    };

    private static IReadOnlyList<string> ChargesOf(NewsEvent told) => told.OffenceCategories.Count > 0 ? told.OffenceCategories : told.Offences;

    private static IEnumerable<((string Party, NewsEventType, NewsCertainty, string SameIn) Key, Told Told)> Tellings(AlertExplanation alert) =>
        from digest in alert.NewsDigests
        let source = alert.Sources.First(source => source.Ref == digest.SourceRef)
        let report = new EventReport(alert.AlertNumber, digest.SourceRef, source.Id)
        from told in digest.Events.Where(told => told is { IsOfThePerson: true, Certainty: NewsCertainty.Stated or NewsCertainty.Requested })
        let judgment = alert.ProfileKey.IsJudgment
        let telling = new Told(told, report, PageUrl.Read(source.Url).Canonical ?? source.Id, judgment ? source.Id : null, judgment ? null : SentenceNaming(told.Actor!, LettersOf(told.QuoteWithoutDateline)))
        from party in PersonKeys.Of([told.Actor!])
        from sameIn in new[] { digest.NamesAnother(told) ? null : DateAndCharges(told), telling.Sentence }.OfType<string>()
        select ((party, told.Type, told.Certainty, sameIn), telling);

    private static string? DateAndCharges(NewsEvent told) =>
        told is { DateValue.Precision: not DatePrecision.Year, Offences.Count: > 0 } ? $"{told.DateValue} {string.Join('|', ChargesOf(told).Order(StringComparer.Ordinal))}" : null;

    private static string? SentenceNaming(string party, string sentence) =>
        sentence.Length >= ReprintedLetters && sentence.Contains(LettersOf(party), StringComparison.Ordinal) ? sentence : null;

    private static string LettersOf(string text) => string.Concat(TextFolding.Nfkc(text).Where(char.IsLetterOrDigit));
}
