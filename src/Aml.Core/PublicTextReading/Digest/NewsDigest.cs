using System.ComponentModel;
using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Rules;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.PublicTextReading.Digest;

public sealed record NewsPerson(
    [property: Description("報導中的姓名或匿稱（如 王姓男子、王男）")][property: Sensitivity(Sensitivity.Personal)] string Name,
    [property: Description("PROFILE_NAME：名單人物（姓名相同，或全文唯一同姓全名的匿稱）；PROFILE_SURNAME：與名單人物同姓的匿稱；OTHER_PERSON：其他人")] NewsMatch Match,
    [property: Description("報導中緊接在姓名前的身分或職稱，依出現順序")] IReadOnlyList<string> Roles,
    [property: Description("依身分或職稱歸類：SUSPECT、VICTIM、WITNESS、OFFICIAL；看不出時為 null")] NewsPartyRole? Party,
    [property: Description("出現次數")] int Mentions,
    [property: Description("報導緊接姓名寫出的識別資訊（性別、年齡、出生日期、身分證字號、國籍、住居地、職業、任職機構），依出現順序")] IReadOnlyList<NewsIdentifier> Identifiers)
{
    internal string Label()
    {
        var notes = new List<string>();
        if (Match == NewsMatch.ProfileName) notes.Add(NewsSummaryWords.ProfileName);
        if (Match == NewsMatch.ProfileSurname) notes.Add(NewsSummaryWords.ProfileSurname);
        notes.AddRange(Roles);
        return NewsSummaryWords.Person(Name, notes);
    }
}

public sealed partial record NewsEvent(
    [property: Description("事件類型，見 /api/v1/codes")] NewsEventType Type,
    [property: Description("STATED：報導陳述；NEGATED：否定或遭駁回；HEDGED：推測、條件或疑問；REQUESTED：僅聲請、非裁定，裁定另列為事件")] NewsCertainty Certainty,
    [property: Description("說法來源：MEDIA（報導本身）、INVESTIGATORS（檢警調）、COURT（法院）、DEFENCE（被告方）、UNNAMED_SOURCE（不具名消息）")] NewsSource Source,
    [property: Description("事件當事人；報導的句型未明確寫出時為 null，原因見 actorBlank")][property: Sensitivity(Sensitivity.Personal)] string? Actor,
    [property: Description("當事人與名單人物的關係；沒有當事人時為 null")] NewsMatch? ActorMatch,
    [property: Description("沒有當事人的原因：NOT_NAMED 為本句未指明對象；UNRESOLVED 為對象待核，請看原文；有當事人時為 null")] NewsActorBlank? ActorBlank,
    [property: Description("日期原文")] string? Date,
    [property: Description("以發布日期換算的日期（民國年、相對日期）；無法換算時為 null")] PartialDate? DateValue,
    [property: Description("機關：地檢署、法院、調查局、金管會等")] string? Agency,
    [property: Description("同句提到的罪名或違法類型；判決主文判無罪而未寫罪名時為起訴的罪名")] IReadOnlyList<string> Offences,
    [property: Description("罪名對應的風險類別（RISK_CATEGORY，依 FATF 指定犯罪類別與洗錢防制法前置犯罪）")] IReadOnlyList<string> OffenceCategories,
    [property: Description("金額原文")] string? Amount,
    [property: Description("刑度原文（徒刑、緩刑、併科罰金、易科罰金、褫奪公權），只用於判決有罪")] string? Penalty,
    [property: Description("檢方求刑原文，只用於起訴")] string? RequestedPenalty,
    [property: Description("報導寫明判決確定或定讞")] bool Final,
    [property: Description("事件所在句子的原文，最多 200 字")][property: Sensitivity(Sensitivity.Personal)] string Quote,
    [property: Description("本句對此當事人的羈押或逮捕載明的程序狀態，依出現順序：REQUESTED 聲請、GRANTED 准許（不表示已執行）、REFUSED 駁回或不准、EXECUTED 載明已執行、NEGATED 否定、UNCERTAIN 未確定、UNSTATED 未載明；其他事件類型省略")] IReadOnlyList<ProcedureState>? ProcedureStates = null)
{
    internal bool IsOfThePerson => ActorMatch == NewsMatch.ProfileName;

    internal bool IsCleared => Type is NewsEventType.Acquittal or NewsEventType.NonIndictment;

    internal string? SuggestedOwner { get; init; }

    internal bool Overturned { get; init; }
    internal bool Vacated { get; init; }

    internal string QuoteWithoutDateline => Dateline().Replace(Quote, "");

    [GeneratedRegex("^(?:〔[^〕]*〕|【[^】]*】|（[^）]*電）)")]
    private static partial Regex Dateline();

    internal bool IsOfTheCase => ActorBlank is not null && Type is NewsEventType.Investigation or NewsEventType.Search;

    internal NewsEvent WithoutTheSentence() => this with { Offences = [], Penalty = null, RequestedPenalty = null, Final = false };

    internal NewsEvent ByItsAgency()
    {
        var (prosecutors, court) = (Agency?.Contains('檢') == true, Agency?.Contains('院') == true);
        var acted = Type switch
        {
            NewsEventType.Indictment or NewsEventType.NonIndictment => prosecutors,
            NewsEventType.Conviction or NewsEventType.Acquittal => court && !prosecutors,
            NewsEventType.RegulatoryPenalty => !court && !prosecutors,
            _ => false,
        };
        return acted ? this : this with { Agency = null };
    }

    internal bool Covers(NewsEvent narrow) =>
        (Type, Certainty, Actor, Overturned, Vacated) == (narrow.Type, narrow.Certainty, narrow.Actor, narrow.Overturned, narrow.Vacated) && narrow.Details().IsSubsetOf(Details())
        && narrow.StatesTold.All(StatesTold.Contains) && (!narrow.IsUnstated || IsUnstated || StatesTold.Contains(ProcedureState.Executed))
        && ReleaseWord == narrow.ReleaseWord;

    internal string? ReleaseWord => Type == NewsEventType.Bail && !Quote.EndsWith('…')
        && EventTriggers.WordsOfRelease(SearchedText.Reading(Quote)) is [var word] && !EventTriggers.IsPlainBail(word) ? word : null;

    internal bool IsUnstated => ProcedureStates is [ProcedureState.Unstated] && Certainty == NewsCertainty.Stated;

    internal IReadOnlyList<ProcedureState> StatesTold => [.. (ProcedureStates ?? []).Where(state => state != ProcedureState.Unstated)];

    internal static List<NewsEvent> InDateOrder(List<NewsEvent> told) =>
        told.TrueForAll(e => e.DateValue is not null) ? [.. told.OrderBy(e => e.DateValue!.Value.LatestDay)] : told;

    internal HashSet<string> Details() =>
        [.. new[] { DateValue?.ToString() ?? Date, Agency, Amount, Penalty, RequestedPenalty }.OfType<string>(), .. Offences, .. Final ? new[] { NewsSummaryWords.Final } : []];

    internal string Cited() => NewsSummaryWords.Quoted(WithoutTheSentence().Phrase() + (Actor is null ? NewsSummaryWords.OwnerToCheck : ""), Quote);

    internal string Phrase()
    {
        var extra = new List<string>();
        if (ReleaseWord is { } word) extra.Add(NewsSummaryWords.ToldAs(word));
        if (Offences.Count > 0) extra.Add(Phrasing.Join(Offences));
        if (Amount is { } amount) extra.Add(amount);
        if (Penalty is { } penalty) extra.Add(penalty);
        if (RequestedPenalty is { } asked) extra.Add(NewsSummaryWords.RequestedPenalty(asked));
        if (Final) extra.Add(NewsSummaryWords.Final);
        if (NewsSummaryWords.Source(Source) is { } source) extra.Add(source);
        if (Overturned) extra.Add(NewsSummaryWords.Overturned);
        if (Vacated) extra.Add(NewsSummaryWords.Vacated);
        if (SuggestedOwner is { } owner) extra.Add(NewsSummaryWords.MayBe(owner));
        return NewsSummaryWords.Phrase(this, extra);
    }
}

public enum UnreadNews { Pending, WaitOver }

public sealed record NewsDigest(
    [property: Description("新聞在來源中的引用編號（S#）")] string SourceRef,
    [property: Description("報導中的人物；名單人物在前")] IReadOnlyList<NewsPerson> People,
    [property: Description("報導中的事件，依出現順序")] IReadOnlyList<NewsEvent> Events,
    [property: Description("由人物與事件依固定句型組成的摘要；每句都來自上列人物與事件")][property: Sensitivity(Sensitivity.Personal)] IReadOnlyList<string> Summary,
    [property: Description("新聞模型讀出的人物、機構與事件，與上列規則結果分開，不參與任何判斷；未設定模型時為 null")] NewsModelReadout? Model = null,
    [property: Description("語言模型指出可能寫到行為手法、地點與日期的報導原句，供人判讀，不參與任何判斷；未設定語言模型或沒有回答時為 null")] ArticleFactsReading? ArticleFacts = null,
    [property: Description("公開資料平台無法使用，這則新聞沒有判讀，人物與事件為空不代表沒有：PENDING 平台恢復後由 PIN_CASE_DOCUMENTS 工作補讀；WAIT_OVER 等待時限（CaseDocuments:MaxWaitMinutes）已過，不再自動補讀。已判讀時省略")] UnreadNews? NotRead = null,
    [property: Description("對象待核（UNRESOLVED）事件的原文段落，供人判讀：相近的原句共用一段，每個事件只在一段中，不參與任何判斷；沒有這種事件時為空。沒有判讀時省略")] IReadOnlyList<ReviewPassage>? UnresolvedPassages = null,
    [property: Description("請優先核對：同一人物有未載明是否執行的逮捕或羈押，全文另載同一程序遭駁回或不准；不參與任何判斷。沒有判讀時省略")] IReadOnlyList<RefusalToCheck>? RefusalsToCheck = null)
{
    internal static NewsDigest Unread(NewsItem news, string sourceRef, UnreadNews unread) =>
        new(sourceRef, [], [], [NewsSummaryWords.Reported(news, $"[{sourceRef}]"), NewsSummaryWords.NoEventsKnown(unread)], NotRead: unread);

    internal IEnumerable<string> RefusalsOf(string actor, string shownAs, string cite) =>
        (RefusalsToCheck ?? []).Where(pair => Events[pair.Alleged].Actor == actor)
            .Select(pair => NewsSummaryWords.CheckTheRefusal(shownAs, [Events[pair.Alleged].Cited(), Events[pair.Refused].Cited()], cite));

    internal string PhraseOf(NewsEvent told) => (NamesAnother(told) ? told.ByItsAgency().WithoutTheSentence() : told.ByItsAgency()).Phrase();

    internal bool NamesAnother(NewsEvent told) => told.Actor is not null
        && (People.Any(p => p.Party != NewsPartyRole.Official && p.Name != told.Actor && told.Quote.Contains(p.Name, StringComparison.Ordinal))
            || Events.Any(e => e.Quote == told.Quote && e.Actor != told.Actor && e.ActorBlank != NewsActorBlank.NotNamed && !e.IsOfTheCase));
}

internal sealed record PlacedPerson(NewsPerson Person, IReadOnlyList<DocumentMention> Mentions);

internal sealed record PlacedEvent(NewsEvent Event, int At);

public static partial class NewsDigests
{
    private const string ProfileKey = "#profile";
    private const int MaxFound = 50_000, MaxPeople = 50, MaxEvents = 100;

    public static NewsDigestReading ReadDigest(NewsText news, IReadOnlyList<string> profileNames, INewsModel? model = null)
    {
        List<string> names = [.. SentenceText.SearchedNames(profileNames)];
        var (people, events) = Build(news, names);
        return new(people.ConvertAll(p => p.Person), events.ConvertAll(e => e.Event), model is null ? null : NewsModelReading.Read(news.Text.Written, names, model));
    }

    internal static (List<PlacedPerson> People, List<PlacedEvent> Events) Build(NewsText news, List<string> names)
    {
        var others = NewsNames.OtherNames(news.Text.Read, news.Text.Written).DistinctBy(SearchedText.Reading, StringComparer.Ordinal).Take(MaxPeople);
        var searched = SearchedText.Of(news.Text, names.Concat(others));
        var owners = new EventOwners(news.ReadAs(searched.Text), Mentions(searched, names.Count));
        var told = Events(owners);
        return (People(owners.News.Text, owners.Mentions), RulingText.Parse(searched) is { Release: false } ruling ? [.. new JudgmentOrder(ruling, owners).Over(told).Take(MaxEvents)] : told);
    }
}
