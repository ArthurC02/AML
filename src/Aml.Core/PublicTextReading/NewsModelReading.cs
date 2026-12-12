using System.ComponentModel;
using Aml.Core.SharedKernel;
using static Aml.Core.PublicTextReading.TaggedEntities;

namespace Aml.Core.PublicTextReading;

public sealed record NewsModelEvent(
    [property: Description("事件類型，見 /api/codes")] NewsEventType Type,
    [property: Description("STATED、NEGATED 或 REQUESTED（模型不讀 HEDGED）")] NewsCertainty Certainty,
    [property: Description("至少一句說了此事件的模型機率（各句合併：1 − Π(1 − p)，取兩位小數）；列出的事件都至少 0.4")] double Probability,
    [property: Description("單句機率最高的句子原文，最多 200 字")][property: Sensitivity(Sensitivity.Personal)] string Quote);

public sealed record NewsModelEntity(
    [property: Description("姓名或機構名；同一對象有多種寫法時取完整姓名")][property: Sensitivity(Sensitivity.Personal)] string Name,
    [property: Description("同一對象在報導中的其他寫法（如只寫名、名字後接「等」）")][property: Sensitivity(Sensitivity.Personal)] IReadOnlyList<string> OtherForms,
    [property: Description("true：機構；false：個人")] bool Organisation,
    [property: Description("模型判斷的身分：SUSPECT、VICTIM、OFFICIAL；其他或看不出時為 null")] NewsParty? Party,
    [property: Description("姓名或其他寫法與名單人物的姓名相同")] bool ProfileName,
    [property: Description("出現次數")] int Mentions,
    [property: Description("模型讀出此對象涉及的事件，依機率由高到低")] IReadOnlyList<NewsModelEvent> Events,
    [property: Description("報導緊接此對象的姓名或其他寫法寫出的識別資訊，以規則讀取（同 people 的 identifiers）")] IReadOnlyList<NewsIdentifier> Identifiers);

// What the small models read; it restates the news and decides nothing.
public sealed record NewsModelReadout(
    [property: Description("模型版本：人物模型與事件模型的檔案雜湊")] string Version,
    [property: Description("模型找到的人物與機構；名單人物在前，其餘依出現次數")] IReadOnlyList<NewsModelEntity> Entities);

public sealed record DefendantRow(string Name, int At, int Length);

/// <summary>Fixed rules correct the models' known errors, each kept for what it gained (model-training.md#reader-rules).</summary>
public static class NewsModelReading
{
    private const int MaxEntities = 50, MaxClassifications = 1200;

    public static NewsModelReadout Read(string text, IReadOnlyList<string> profileNames, INewsModel model, IReadOnlyList<DefendantRow>? tableRows = null)
    {
        text = TextFolding.ForReading(text);
        profileNames = [.. profileNames.Select(TextFolding.ForReading)];
        var tagged = TaggedEntities.Entities(text, model.Tag(text)).ToList();
        TakeWrittenProfileName(text, tagged, profileNames);
        var entities = tagged
            .Select(e => (e, Profile: e.Forms.Any(f => profileNames.Contains(f, StringComparer.OrdinalIgnoreCase))))
            .OrderByDescending(x => x.Profile).ThenByDescending(x => x.e.Mentions).Take(MaxEntities).ToList();
        var mentioned = entities.Select(x => x.e).ToList();
        var best = Events(text, mentioned, model, tableRows);
        return new NewsModelReadout(model.Version, entities.Select((x, i) => new NewsModelEntity(x.e.Name, x.e.Forms.Where(f => f != x.e.Name).ToList(),
            IsOrganisation(x.e.Role), Party(x.e.Role), x.Profile, x.e.Mentions, best[i].Ordered(),
            IsOrganisation(x.e.Role) ? [] : NewsIdentifiers.Read(text, x.e.Forms))).ToList());
    }

    // No tagged person has a Profile name, but exactly one has a form holding or held by one written in the text (the
    // tagger cut it short or took a word too many): that person is the Profile person, the written names their forms.
    private static void TakeWrittenProfileName(string text, List<Entity> tagged, IReadOnlyList<string> profileNames)
    {
        var written = profileNames.Where(n => n.Length > 1 && text.Contains(n, StringComparison.Ordinal)).Distinct().OrderByDescending(n => n.Length).ToList();
        if (written.Count == 0 || tagged.Exists(e => e.Forms.Any(f => profileNames.Contains(f, StringComparer.OrdinalIgnoreCase)))) return;
        var close = tagged.Where(e => !IsOrganisation(e.Role) && e.Forms.Any(f => written.Exists(n => Same(f, n)))).ToList();
        if (close.Count != 1) return;
        tagged[tagged.IndexOf(close[0])] = close[0] with { Name = written[0].Length > close[0].Name.Length ? written[0] : close[0].Name, Forms = [.. written.Union(close[0].Forms)] };
    }

    // One holds the other, but a two-character name is not the same as a three-character one holding it.
    private static bool Same(string a, string b) => a.Length <= b.Length ? b.Contains(a, StringComparison.Ordinal) && !(a.Length == 2 && b.Length == 3) : Same(b, a);

    private static List<EventAnswers.ListedEvents> Events(string text, List<Entity> mentioned, INewsModel model, IReadOnlyList<DefendantRow>? tableRows)
    {
        var sentences = EventQuestions.Sentences(text);
        var release = EventQuestions.IsRelease(sentences);
        var asked = EventQuestions.Asked(sentences, mentioned, release).Take(MaxClassifications).ToList();
        var table = EventQuestions.TableQuestions(text, mentioned, tableRows).Distinct().Take(MaxClassifications - asked.Count).ToList();
        var answers = asked.Count == 0 ? [] : model.Events(text, [.. asked.Select(q => (q.Form, q.Sentence))]);
        var defendants = CourtOrder.Defendants(sentences, mentioned, release);
        var best = EventAnswers.Said(mentioned, asked, answers, defendants, release).Select(d => d.Listed()).ToList();
        var read = table.Count == 0 ? [] : model.Events(text, [.. table.Select(x => (x.Form, x.Quote))]);
        foreach (var (q, labels) in table.Zip(read)) best[q.Entity].KeepStronger(labels, q.Quote);
        foreach (var b in best) b.DropFiledAppeal(release);
        foreach (var (i, steps) in CourtOrder.Order(sentences, mentioned, defendants)) best[i].KeepOrdered(steps);
        return best;
    }
}
