using System.ComponentModel;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.AskingAgain;
using Aml.Core.PublicTextReading.NewsModels.Corrections;
using Aml.Core.PublicTextReading.NewsModels.PairedEvidence;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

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

    public static NewsModelReadout Read(string text, IReadOnlyList<string> profileNames, INewsModel model) =>
        Read(new DocumentText(text), profileNames, model);

    public static NewsModelReadout Read(DocumentText document, IReadOnlyList<string> profileNames, INewsModel model)
    {
        var log = new AnswerLog(model);
        var (roster, text) = Tagged(document, profileNames, model);
        roster = Asked(roster, log);
        var best = Listed(roster, log, pooled: model.EventEvidence is not null);
        var evidence = model.EventEvidence is null ? null : Guarded(() => new PairedEvidenceReading(roster, log.Answers, model).Evidence(best));
        if (model.EventEvidence is not null && evidence is null) best = Listed(roster, model, pooled: false);
        var decided = (evidence?.Subjects ?? []).Select(s => (s.Actors, Steps: Guarded(() => new SubjectEvidence(s.Index, s.Actors, evidence!).Decided()))).ToList();
        foreach (var (actors, steps) in decided.Where(d => d.Steps is not null)) PairedEvidenceReading.Settle(best, actors, steps!);
        return new NewsModelReadout(model.Version, [.. roster.Entities.Select((e, i) => Entity(text, e, best[i]) with { ProfileName = roster.Profile[i] })]);
    }

    private static NewsModelEntity Entity(WrittenText text, TaggedEntity read, EventAnswers.ListedEvents listed)
    {
        var forms = read.Forms.SelectMany(text.Writings).ToList();
        var name = text.FirstWriting(read.Name) ?? CjkText.MaskedForm(forms.First(f => SearchedText.NameKey(CjkText.MaskedForm(f)) == SearchedText.NameKey(read.Name)));
        return new(name, forms.FindAll(f => f != name), read.Organisation, read.Party, ProfileName: false, read.Mentions,
            listed.Ordered().ConvertAll(e => e with { Quote = text.FirstWriting(e.Quote) ?? "" }), read.Organisation ? [] : NewsIdentifiers.Read(text, read.Forms));
    }

    private static T? Guarded<T>(Func<T> read) where T : class
    {
        try
        {
            return read();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static (EventRoster Roster, WrittenText Text) Tagged(DocumentText written, IReadOnlyList<string> searchedNames, INewsModel model)
    {
        var searched = SearchedText.Of(written.Text, searchedNames);
        var spans = model.Tag(searched.Text.Read);
        var rows = written.DefendantRows ?? [];
        searched = SearchedText.Of(written.Text, [.. searchedNames, .. rows.Select(r => r.Name), .. TaggedEntities.PersonNames(searched.Text, spans)]);
        var document = new DocumentText(searched.Text.Read, [.. rows.Select((r, i) => r with { Name = searched.Names[searchedNames.Count + i] })]);
        return (Tagged(document, [.. searched.Names.Take(searchedNames.Count)], spans), searched.Text);
    }

    private static EventRoster Tagged(DocumentText document, IReadOnlyList<string> profileNames, IReadOnlyList<TaggedSpan> spans)
    {
        var tagged = TaggedEntities.Entities(document.Text, spans).ToList();
        List<string> names = [.. tagged.Select(e => e.Name)];
        TaggedEntities.TakeWrittenProfileName(document.Text, tagged, profileNames);
        var entities = tagged
            .Select(e => (e, Profile: e.Forms.Any(f => profileNames.Contains(f, StringComparer.OrdinalIgnoreCase))))
            .OrderByDescending(x => x.Profile).ThenByDescending(x => x.e.Mentions).Take(MaxEntities).ToList();
        var sentences = EventQuestions.Sentences(document.Text);
        return new(document, entities.Select(x => x.e).ToList(), sentences, [], [], EventQuestions.IsRelease(sentences),
            entities.Select(x => x.Profile).ToList(), profileNames.Count > 0, names);
    }

    private static EventRoster Asked(EventRoster people, AnswerLog model)
    {
        var asked = EventQuestions.Asked(people.Sentences, people.Entities, people.Release).Take(EventQuestions.MaxClassifications).ToList();
        var pairs = asked.Select(q => (q.Form, q.Sentence)).Distinct().ToList();
        var answers = pairs.Zip(model.Events(pairs)).ToDictionary(x => x.First, x => x.Second);
        return people with { Questions = asked, Answers = [.. asked.Select(q => answers[(q.Form, q.Sentence)])] };
    }

    private static List<EventAnswers.ListedEvents> Listed(EventRoster roster, INewsModel model, bool pooled)
    {
        var defendants = CourtOrder.Defendants(roster.Sentences, roster.Entities, roster.Release);
        var counted = pooled ? roster with { Answers = RepeatedSentences.Pool(roster.Questions, roster.Answers) } : roster;
        var best = EventAnswers.Said(counted, defendants).Select(d => d.Listed()).ToList();
        var remaining = EventQuestions.MaxClassifications - roster.Questions.Count;
        var table = EventQuestions.TableQuestions(roster.Document, roster.Entities).Distinct().Take(remaining).ToList();
        foreach (var (q, labels) in table.Zip(model.Events([.. table.Select(x => (x.Form, x.Quote))]))) best[q.Entity].KeepStronger(labels, q.Quote);
        new EventOwnership(roster, model, remaining - table.Count).Check(best);
        if (!roster.Release && !roster.TableRows) Corrected(roster, best, model);
        foreach (var b in best) ListedEventRules.DropFiledAppeal(b, roster.Release);
        foreach (var (i, steps) in CourtOrderSteps.Order(roster.Sentences, roster.Entities, defendants)) CourtOrderSteps.KeepOrdered(best[i], steps);
        return best;
    }

    private static void Corrected(EventRoster roster, List<EventAnswers.ListedEvents> best, INewsModel model)
    {
        AttributionChecks.CheckAttribution(roster, best, model.EventInputFits);
        if (!roster.Judgment) SeparateBail.Check(roster, best, model.EventInputFits);
        CountedDetention.Check(roster, best, model.EventInputFits);
    }
}
