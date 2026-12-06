using System.ComponentModel;
using Aml.Core.Normalization;
using Aml.Core.Screening.Stage;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.PublicText;

// The legal-event inventory follows the ACE / Rich ERE Justice events, narrowed to Taiwanese criminal procedure and the
// regulators' sanctions (watchlist-and-adverse-information.md#news-digest).
public enum NewsEventType
{
    Investigation, Search, Questioning, Arrest, Referral, Detention, Bail, AssetRestraint, Indictment, NonIndictment,
    Conviction, Acquittal, Appeal, Confiscation, Fine, RegulatoryPenalty, WantedNotice, Extradition,
    PriorRecord,
}

public enum NewsCertainty { Stated, Negated, Hedged, Requested }

public enum NewsSource { Media, Investigators, Court, Defence, UnnamedSource }

public enum NewsParty { Suspect, Victim, Witness, Official }

public enum NewsMatch { ProfileName, ProfileSurname, OtherPerson }

public sealed record NewsPerson(
    [property: Description("報導中的姓名或匿稱（如 王姓男子、王男）")][property: Sensitivity(Sensitivity.Personal)] string Name,
    [property: Description("PROFILE_NAME：名單人物（姓名相同，或全文唯一同姓全名的匿稱）；PROFILE_SURNAME：與名單人物同姓的匿稱；OTHER_PERSON：其他人")] NewsMatch Match,
    [property: Description("報導中緊接在姓名前的身分或職稱，依出現順序")] IReadOnlyList<string> Roles,
    [property: Description("依身分或職稱歸類：SUSPECT、VICTIM、WITNESS、OFFICIAL；看不出時為 null")] NewsParty? Party,
    [property: Description("出現次數")] int Mentions,
    [property: Description("報導緊接姓名寫出的識別資訊（性別、年齡、出生日期、身分證字號、國籍、住居地、職業、任職機構），依出現順序")] IReadOnlyList<NewsIdentifier> Identifiers);

public sealed record NewsEvent(
    [property: Description("事件類型，見 /api/codes")] NewsEventType Type,
    [property: Description("STATED：報導陳述；NEGATED：否定或遭駁回；HEDGED：推測、條件或疑問；REQUESTED：已聲請、尚未裁定")] NewsCertainty Certainty,
    [property: Description("說法來源：MEDIA（報導本身）、INVESTIGATORS（檢警調）、COURT（法院）、DEFENCE（被告方）、UNNAMED_SOURCE（不具名消息）")] NewsSource Source,
    [property: Description("事件當事人；報導未指明時為 null")][property: Sensitivity(Sensitivity.Personal)] string? Actor,
    [property: Description("當事人與名單人物的關係；未指明當事人時為 null")] NewsMatch? ActorMatch,
    [property: Description("日期原文")] string? Date,
    [property: Description("以發布日期換算的日期（民國年、相對日期）；無法換算時為 null")] PartialDate? DateValue,
    [property: Description("機關：地檢署、法院、調查局、金管會等")] string? Agency,
    [property: Description("同句提到的罪名或違法類型")] IReadOnlyList<string> Offences,
    [property: Description("罪名對應的風險類別（RISK_CATEGORY，依 FATF 指定犯罪類別與洗錢防制法前置犯罪）")] IReadOnlyList<string> OffenceCategories,
    [property: Description("金額原文")] string? Amount,
    [property: Description("刑度原文（徒刑、緩刑、併科罰金、易科罰金、褫奪公權），只用於判決有罪")] string? Penalty,
    [property: Description("檢方求刑原文，只用於起訴")] string? RequestedPenalty,
    [property: Description("報導寫明判決確定或定讞")] bool Final,
    [property: Description("事件所在句子的原文，最多 200 字")][property: Sensitivity(Sensitivity.Personal)] string Quote);

// Restates what the attached news says, by fixed rules; it adds no finding and decides nothing (docs/decisions.md#sources-and-list-types).
public sealed record NewsDigest(
    [property: Description("新聞在來源中的引用編號（S#）")] string SourceRef,
    [property: Description("報導中的人物；名單人物在前")] IReadOnlyList<NewsPerson> People,
    [property: Description("報導中的事件，依出現順序")] IReadOnlyList<NewsEvent> Events,
    [property: Description("由人物與事件依固定句型組成的摘要；每句都來自上列人物與事件")][property: Sensitivity(Sensitivity.Personal)] IReadOnlyList<string> Summary,
    [property: Description("新聞模型讀出的人物、機構與事件，與上列規則結果分開，不參與任何判斷；未設定模型時為 null")] NewsModelReadout? Model = null);

/// <summary>
/// What a digest reads from one news item's text (<see cref="NewsDigests.ReadDigest"/>): its people, events and the news
/// models' readout, without the citation and the summary, which the Case adds (<see cref="NewsDigests.Cite"/>). Plain data:
/// the platform reads it and carries it as JSON (platform-contract.md#operations).
/// </summary>
public sealed record NewsDigestReading(IReadOnlyList<NewsPerson> People, IReadOnlyList<NewsEvent> Events, NewsModelReadout? Model = null);

/// <summary>
/// Reads people, their roles and the legal events of one attached news item by rules (watchlist-and-adverse-information.md#news-digest).
/// Linear in the text: names, triggers and slots are found by fixed patterns, sentence by sentence and clause by clause.
/// </summary>
public static partial class NewsDigests
{
    private const string ProfileKey = "#profile";
    private const int MaxMentions = 2000, MaxPerName = 500, MaxFound = 50_000, MaxPeople = 50, MaxEvents = 100, MaxTriggers = 1000,
        MaxQuote = 200, MaxPhrases = 8, MaxOffences = 5, CueWindow = 200, MaxSlotText = 2000, MaxDates = 10;

    private sealed record Mention(int At, int Length, string Key, string Name, NewsMatch Match, string? Role, bool Anonymous = false);

    /// <param name="asOf">The analysis date: bounds a written year when the news item has no publication date.</param>
    public static NewsDigest? Build(NewsItem? news, IReadOnlyList<string> profileNames, string sourceRef, INewsModel? model = null, DateOnly? asOf = null) =>
        news is null ? null : Cite(news, ReadDigest(news.Text, profileNames, model, news.PublishedOn, asOf), sourceRef);

    /// <summary>What the digest of a news item with <paramref name="text"/> and <paramref name="publishedOn"/> reads: all of
    /// it that depends on the text, read where the text is read (the platform, or this host).</summary>
    /// <param name="asOf">The analysis date: bounds a written year when the news item has no publication date.</param>
    public static NewsDigestReading ReadDigest(string text, IReadOnlyList<string> profileNames, INewsModel? model = null, PartialDate? publishedOn = null, DateOnly? asOf = null)
    {
        var (people, events, _, readout, _) = Read(text, profileNames, model, publishedOn: publishedOn, asOf: asOf);
        return new(people, events, readout);
    }

    /// <summary>The digest of <paramref name="news"/> from its <paramref name="reading"/>: cited as <paramref name="sourceRef"/>
    /// (the Case's own reference) and summarised by the fixed sentence patterns.</summary>
    public static NewsDigest Cite(NewsItem news, NewsDigestReading reading, string sourceRef) =>
        new(sourceRef, reading.People, reading.Events, Summary(news, sourceRef, reading.People, reading.Events), reading.Model);

    /// <returns>The people, the events with the place of each event's quote in the text (<c>EventsAt</c>, in the events'
    /// order, so two equal quotes keep their own places), the models' reading and each person's mentions.</returns>
    internal static (List<NewsPerson> People, List<NewsEvent> Events, IReadOnlyList<int> EventsAt, NewsModelReadout? Model,
        IReadOnlyList<IReadOnlyList<(int At, int Length)>> Mentions) Read(string text, IReadOnlyList<string> profileNames,
        INewsModel? model, IReadOnlyList<DefendantRow>? tableRows = null, PartialDate? publishedOn = null, DateOnly? asOf = null)
    {
        // The text and the names in their reading fold, so a direct caller reads as the Case does.
        text = TextFolding.ForReading(text);
        var names = profileNames.Take(100).Where(n => n.Length > 1).Select(TextFolding.ForReading).ToList();
        var surnames = names.Where(n => CjkText.IsCjk(n[0])).Select(Surname).ToHashSet(StringComparer.Ordinal);
        var mentions = Mentions(text, names, surnames);
        // Quoted speech is a claim: no event is read inside it (as for the legal stage), but names are.
        var blanked = StagePatterns.Quoted().Replace(text, m => TextSpacing.Blank(m.Length));
        var grouped = People(text, mentions);
        var people = grouped.Select(g => g.Person).ToList();
        // An event names its person as the people list does: by the first full name, else the first form.
        var shownAs = mentions.GroupBy(m => m.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (g.FirstOrDefault(m => !m.Anonymous) ?? g.First()).Name, StringComparer.Ordinal);
        var eventsAt = new List<int>();
        var events = Events(text, blanked, mentions, shownAs, publishedOn, publishedOn?.Year ?? asOf?.Year, eventsAt);
        return (people, events, eventsAt, model is null ? null : NewsModelReading.Read(text, names, model, tableRows), grouped.Select(g => g.Mentions).ToList());
    }

}
