using System.ComponentModel;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.AskingAgain;
using Aml.Core.PublicTextReading.NewsModels.Corrections;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.PairedEvidence;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.TaggedEntity;

namespace Aml.Core.PublicTextReading.NewsModels;

public sealed record NewsModelEntity(
    [property: Description("姓名或機構名；同一對象有多種寫法時取完整姓名")][property: Sensitivity(Sensitivity.Personal)] string Name,
    [property: Description("同一對象在報導中的其他寫法（如只寫名、名字後接「等」）")][property: Sensitivity(Sensitivity.Personal)] IReadOnlyList<string> OtherForms,
    [property: Description("true：機構；false：個人")] bool Organisation,
    [property: Description("模型判斷的身分：SUSPECT、VICTIM、OFFICIAL；其他或看不出時為 null")] NewsParty? Party,
    [property: Description("姓名或其他寫法與名單人物的姓名相同")] bool ProfileName,
    [property: Description("出現次數")] int Mentions,
    [property: Description("模型讀出此對象涉及的事件，依機率由高到低")] IReadOnlyList<NewsModelEvent> Events,
    [property: Description("報導緊接此對象的姓名或其他寫法寫出的識別資訊，以規則讀取（同 people 的 identifiers）")] IReadOnlyList<NewsIdentifier> Identifiers);

public sealed record NewsModelReadout(
    [property: Description("模型版本：人物模型與事件模型的檔案雜湊")] string Version,
    [property: Description("模型找到的人物與機構；名單人物在前，其餘依出現次數")] IReadOnlyList<NewsModelEntity> Entities);

public static class NewsModelReading
{
    private const int MaxEntities = 50;

    public static NewsModelReadout Read(string text, IReadOnlyList<string> profileNames, INewsModel model) => Read(new DocumentText(text), profileNames, model);

    public static NewsModelReadout Read(DocumentText document, IReadOnlyList<string> profileNames, INewsModel model) =>
        Read(document, profileNames, new PairedModels(model, EvidenceBounds.Default));

    internal static NewsModelReadout Read(DocumentText document, IReadOnlyList<string> profileNames, PairedModels models)
    {
        var model = models.Events;
        var log = models.Complete ? new AnswerLog(model) : null;
        var reader = (INewsModel?)log ?? model;
        var folded = document with { Text = TextFolding.ForReading(document.Text) };
        var people = Tagged(folded, [.. profileNames.Select(TextFolding.ForReading)], reader);
        var roster = Asked(people, reader);
        var best = Listed(roster, reader, pooled: log is not null);
        if (log is not null && !new PairedEvidenceReading(roster, log.Answers, models).Revise(best))
            best = Listed(Asked(people, model), model, pooled: false);
        return new NewsModelReadout(model.Version, roster.Entities.Select((e, i) => new NewsModelEntity(e.Name, e.Forms.Where(f => f != e.Name).ToList(),
            IsOrganisation(e.Role), Party(e.Role), roster.Profile[i], e.Mentions, best[i].Ordered(),
            IsOrganisation(e.Role) ? [] : NewsIdentifiers.Read(roster.Text, e.Forms))).ToList());
    }

    private static EventRoster Tagged(DocumentText document, IReadOnlyList<string> profileNames, INewsModel model)
    {
        var tagged = TaggedEntities.Entities(document.Text, model.Tag(document.Text)).ToList();
        List<string> names = [.. tagged.Select(e => e.Name)];
        TaggedEntities.TakeWrittenProfileName(document.Text, tagged, profileNames);
        var entities = tagged
            .Select(e => (e, Profile: e.Forms.Any(f => profileNames.Contains(f, StringComparer.OrdinalIgnoreCase))))
            .OrderByDescending(x => x.Profile).ThenByDescending(x => x.e.Mentions).Take(MaxEntities).ToList();
        var sentences = EventQuestions.Sentences(document.Text);
        return new(document, entities.Select(x => x.e).ToList(), sentences, [], [], EventQuestions.IsRelease(sentences),
            entities.Select(x => x.Profile).ToList(), profileNames.Count > 0, names);
    }

    private static EventRoster Asked(EventRoster people, INewsModel model)
    {
        var asked = EventQuestions.Asked(people.Sentences, people.Entities, people.Release).Take(EventQuestions.MaxClassifications).ToList();
        return people with { Questions = asked, Answers = EventEvidence.Read(model, people.Text, asked) };
    }

    private static List<EventAnswers.ListedEvents> Listed(EventRoster roster, INewsModel model, bool pooled)
    {
        var defendants = CourtOrder.Defendants(roster.Sentences, roster.Entities, roster.Release);
        var counted = pooled ? roster with { Answers = RepeatedSentences.Pool(roster.Questions, roster.Answers) } : roster;
        var best = EventAnswers.Said(counted, defendants).Select(d => d.Listed()).ToList();
        var remaining = EventQuestions.MaxClassifications - roster.Questions.Count;
        var table = EventQuestions.TableQuestions(roster.Document, roster.Entities).Distinct().Take(remaining).ToList();
        var read = table.Count == 0 ? [] : model.Events(roster.Text, [.. table.Select(x => (x.Form, x.Quote))]);
        foreach (var (q, labels) in table.Zip(read).Take(read.Count == table.Count ? table.Count : 0)) best[q.Entity].KeepStronger(labels, q.Quote);
        if (model.EventInputFits is not null) new EventOwnership(roster, model, remaining - table.Count).Check(best);
        if (model.EventInputFits is { } fits && !roster.Release && !roster.TableRows) CheckProse(roster, best, fits);
        foreach (var b in best) ListedEventRules.DropFiledAppeal(b, roster.Release);
        foreach (var (i, steps) in CourtOrderSteps.Order(roster.Sentences, roster.Entities, defendants)) CourtOrderSteps.KeepOrdered(best[i], steps);
        return best;
    }

    private static void CheckProse(EventRoster roster, List<EventAnswers.ListedEvents> best, Func<string, string, bool> fits)
    {
        AttributionChecks.CheckAttribution(roster, best, fits);
        if (!roster.Judgment) SeparateBail.Check(roster, best, fits);
        CountedDetention.Check(roster, best, fits);
    }
}
