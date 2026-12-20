using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.PublicTextReading.NewsModels;
using static Aml.Core.SharedKernel.EnumCodes;

namespace Aml.Core.Cases.Report;

public sealed partial record CaseReport
{
    private static ReportTable NewsPeople(IReadOnlyList<HitExplanation> hits) => new("新聞人物",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("姓名", "newsDigest.people[].name", "報導中的姓名或匿稱", Identifying: true),
        new("與名單人物", "newsDigest.people[].match", "PROFILE_NAME、PROFILE_SURNAME 或 OTHER_PERSON"),
        new("身分或職稱", "newsDigest.people[].roles", "報導中緊接在姓名前的身分或職稱"),
        new("角色", "newsDigest.people[].party", "SUSPECT、VICTIM、WITNESS 或 OFFICIAL；空白為看不出"),
        new("出現次數", "newsDigest.people[].mentions", "出現次數"),
        new("識別資訊", "newsDigest.people[].identifiers", "報導緊接姓名寫出的性別、年齡、出生日期、身分證字號（已遮罩）、國籍、住居地、職業與任職機構", Identifying: true),
    ], hits.SelectMany(h => h.AllNewsDigests().SelectMany(n => n.People).Select(p => (IReadOnlyList<object?>)
        [h.HitNumber, p.Name, Code(p.Match), Joined(p.Roles), p.Party is { } party ? Code(party) : null, p.Mentions,
         Joined(p.Identifiers.Select(i => $"{Code(i.Kind)} {i.Text ?? i.Number}"))])),
        hits.SelectMany(h => h.AllNewsDigests().SelectMany(n => n.People).SelectMany(p => p.Identifiers.Select(i => ("識別資訊", CodeCatalog.Find(i.Kind))))));

    private static ReportTable NewsEvents(IReadOnlyList<HitExplanation> hits) => new("新聞事件",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("事件", "newsDigest.events[].type", "事件類型"),
        new("確定程度", "newsDigest.events[].certainty", "STATED、NEGATED、HEDGED 或 REQUESTED"),
        new("說法來源", "newsDigest.events[].source", "MEDIA、INVESTIGATORS、COURT、DEFENCE 或 UNNAMED_SOURCE"),
        new("當事人", "newsDigest.events[].actor", "事件當事人；空白為報導未指明", Identifying: true),
        new("與名單人物", "newsDigest.events[].actorMatch", "當事人與名單人物的關係"),
        new("日期", "newsDigest.events[].date", "日期原文"),
        new("換算日期", "newsDigest.events[].dateValue", "以發布日期換算的日期"),
        new("機關", "newsDigest.events[].agency", "地檢署、法院、調查局、金管會等"),
        new("罪名", "newsDigest.events[].offences", "同句提到的罪名或違法類型"),
        new("風險類別", "newsDigest.events[].offenceCategories", "罪名對應的 RISK_CATEGORY"),
        new("金額", "newsDigest.events[].amount", "金額原文"),
        new("刑度", "newsDigest.events[].penalty", "刑度原文"),
        new("求刑", "newsDigest.events[].requestedPenalty", "檢方求刑原文"),
        new("判決確定", "newsDigest.events[].final", "報導寫明判決確定或定讞"),
        new("原文", "newsDigest.events[].quote", "事件所在句子的原文", Identifying: true),
    ], hits.SelectMany(h => h.AllNewsDigests().SelectMany(n => n.Events).Select(e => (IReadOnlyList<object?>)
        [h.HitNumber, Code(e.Type), Code(e.Certainty), Code(e.Source), e.Actor, e.ActorMatch is { } m ? Code(m) : null, e.Date, e.DateValue?.ToString(), e.Agency,
         Joined(e.Offences), Joined(e.OffenceCategories), e.Amount, e.Penalty, e.RequestedPenalty, YesNo(e.Final), e.Quote])));

    private static ReportTable ModelEntities(IReadOnlyList<HitExplanation> hits) => new("模型人物",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("名稱", "newsDigest.model.entities[].name", "新聞模型找到的姓名或機構名", Identifying: true),
        new("其他寫法", "newsDigest.model.entities[].otherForms", "同一對象在報導中的其他寫法", Identifying: true),
        new("機構", "newsDigest.model.entities[].organisation", "是：機構；否：個人"),
        new("角色", "newsDigest.model.entities[].party", "SUSPECT、VICTIM 或 OFFICIAL；空白為其他或看不出"),
        new("名單人物", "newsDigest.model.entities[].profileName", "姓名與名單人物相同"),
        new("出現次數", "newsDigest.model.entities[].mentions", "出現次數"),
        new("模型版本", "newsDigest.model.version", "人物模型與事件模型的檔案雜湊"),
    ], hits.SelectMany(h => h.AllNewsDigests().Select(n => n.Model).OfType<NewsModelReadout>().SelectMany(m => m.Entities.Select(e => (IReadOnlyList<object?>)
        [h.HitNumber, e.Name, Joined(e.OtherForms), YesNo(e.Organisation), e.Party is { } p ? Code(p) : null, YesNo(e.ProfileName), e.Mentions, m.Version]))));

    private static ReportTable ModelEvents(IReadOnlyList<HitExplanation> hits) => new("模型事件",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("名稱", "newsDigest.model.entities[].name", "事件當事人，對應模型人物", Identifying: true),
        new("事件", "newsDigest.model.entities[].events[].type", "事件類型"),
        new("確定程度", "newsDigest.model.entities[].events[].certainty", "STATED、NEGATED 或 REQUESTED"),
        new("機率", "newsDigest.model.entities[].events[].probability", "模型機率，至少 0.4"),
        new("原文", "newsDigest.model.entities[].events[].quote", "機率最高的句子原文", Identifying: true),
    ], hits.SelectMany(h => h.AllNewsDigests().SelectMany(n => n.Model?.Entities ?? []).SelectMany(e => e.Events.Select(v => (IReadOnlyList<object?>)
        [h.HitNumber, e.Name, Code(v.Type), Code(v.Certainty), v.Probability, v.Quote]))));
}
