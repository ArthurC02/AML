using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.SharedKernel.EnumCodes;

namespace Aml.Core.PublicTextReading.Digest;

public static partial class NewsDigests
{
    // Fixed sentence patterns (Reiter & Dale); nothing is reworded or added.
    private static List<string> Summary(NewsItem news, string sourceRef, IReadOnlyList<NewsPerson> people, IReadOnlyList<NewsEvent> events)
    {
        var cite = sourceRef.Length > 0 ? $"[{sourceRef}]" : "";
        var lines = new List<string> { $"{news.Publisher}{(news.PublishedOn is { } d ? $"（{d}）" : "")}報導「{news.Title}」{cite}。" };
        if (people.Count > 0) lines.Add($"報導人物：{string.Join("、", people.Select(PersonLabel))}。");
        // The people in their order, then any actor past the people cap, then events with nobody named.
        var actors = people.Select(p => p.Name).Concat(events.Select(e => e.Actor).OfType<string>()).Distinct(StringComparer.Ordinal).Select(a => (string?)a).Append(null);
        lines.AddRange(actors.Select(actor => ActorLine(actor, events, cite)).OfType<string>());
        if (events.Count == 0) lines.Add("報導中未讀到偵查、起訴、判決等事件。");
        return lines;
    }

    private static string? ActorLine(string? actor, IReadOnlyList<NewsEvent> events, string cite)
    {
        var own = events.Where(e => e.Actor == actor).DistinctBy(e => (e.Type, e.Certainty)).Take(MaxPhrases).ToList();
        if (own.Count == 0) return null;
        if (own.TrueForAll(e => e.DateValue is not null)) own = [.. own.OrderBy(e => e.DateValue!.Value.LatestDay)];
        return $"{actor ?? "未指明對象"}：{string.Join("；", own.Select(Phrase))}{cite}。";
    }

    private static string PersonLabel(NewsPerson p)
    {
        var notes = new List<string>();
        if (p.Match == NewsMatch.ProfileName) notes.Add("名單人物");
        if (p.Match == NewsMatch.ProfileSurname) notes.Add("與名單人物同姓的匿稱");
        notes.AddRange(p.Roles);
        return notes.Count > 0 ? $"{p.Name}（{string.Join("；", notes)}）" : p.Name;
    }

    private static string Phrase(NewsEvent e)
    {
        var verb = e.Certainty switch
        {
            NewsCertainty.Negated => "未" + Label(e.Type),
            NewsCertainty.Hedged => Label(e.Type) + "（報導為推測、條件或疑問）",
            NewsCertainty.Requested => "聲請" + Label(e.Type) + "（尚未裁定）",
            _ => Label(e.Type),
        };
        var extra = new List<string>();
        if (e.Offences.Count > 0) extra.Add(string.Join("、", e.Offences));
        if (e.Amount is { } amount) extra.Add(amount);
        if (e.Penalty is { } penalty) extra.Add(penalty);
        if (e.RequestedPenalty is { } asked) extra.Add("求刑" + asked);
        if (e.Final) extra.Add("判決確定");
        if (SourceLabel(e.Source) is { } source) extra.Add(source);
        var date = e.DateValue?.ToString() ?? e.Date;
        return $"{(date is null ? "" : date + " ")}{e.Agency}{verb}{(extra.Count > 0 ? $"（{string.Join("；", extra)}）" : "")}";
    }

    private static string? SourceLabel(NewsSource source) => source switch
    {
        NewsSource.Investigators => "檢警調說法",
        NewsSource.Court => "法院認定",
        NewsSource.Defence => "被告方說法",
        NewsSource.UnnamedSource => "不具名消息",
        _ => null,
    };

    private static string Label(NewsEventType type) => type switch
    {
        NewsEventType.Investigation => "偵辦或調查",
        NewsEventType.Search => "搜索",
        NewsEventType.Questioning => "約談",
        NewsEventType.Arrest => "逮捕或拘提",
        NewsEventType.Referral => "移送",
        NewsEventType.Detention => "羈押",
        NewsEventType.Bail => "交保或釋放",
        NewsEventType.AssetRestraint => "扣押或凍結",
        NewsEventType.Indictment => "起訴",
        NewsEventType.NonIndictment => "不起訴",
        NewsEventType.Conviction => "判決有罪",
        NewsEventType.Acquittal => "判決無罪",
        NewsEventType.Appeal => "上訴或更審",
        NewsEventType.Confiscation => "沒收或追徵",
        NewsEventType.Fine => "罰金",
        NewsEventType.RegulatoryPenalty => "行政裁罰",
        NewsEventType.WantedNotice => "通緝",
        NewsEventType.Extradition => "遣返或引渡",
        NewsEventType.PriorRecord => "前案紀錄",
        _ => Code(type),
    };
}
