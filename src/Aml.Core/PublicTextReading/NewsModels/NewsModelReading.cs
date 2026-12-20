using System.ComponentModel;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.AskingAgain;
using Aml.Core.PublicTextReading.NewsModels.Corrections;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.PairedEvidence;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;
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

// What the small models read; it restates the news and decides nothing.
public sealed record NewsModelReadout(
    [property: Description("模型版本：人物模型與事件模型的檔案雜湊")] string Version,
    [property: Description("模型找到的人物與機構；名單人物在前，其餘依出現次數")] IReadOnlyList<NewsModelEntity> Entities);

/// <summary>Fixed rules correct the models' known errors, each kept for what it gained (model-training.md#reader-rules).</summary>
public static class NewsModelReading
{
    private const int MaxEntities = 50;

    public static NewsModelReadout Read(string text, IReadOnlyList<string> profileNames, INewsModel model, IReadOnlyList<DefendantRow>? tableRows = null) =>
        Read(text, profileNames, model, tableRows, EvidenceBounds.Default);

    internal static NewsModelReadout Read(string text, IReadOnlyList<string> profileNames, INewsModel model, IReadOnlyList<DefendantRow>? tableRows,
        EvidenceBounds bounds)
    {
        text = TextFolding.ForReading(text);
        profileNames = [.. profileNames.Select(TextFolding.ForReading)];
        // Paired evidence is opt-in: without it the reading runs on the model as given.
        var evidence = model.EventInputFits is null ? null : model.EventEvidence;
        var log = evidence is null ? null : new AnswerLog(model);
        var reader = (INewsModel?)log ?? model;
        var tagged = TaggedEntities.Entities(text, reader.Tag(text)).ToList();
        List<string> taggedNames = evidence is null ? [] : [.. tagged.Select(e => e.Name)];
        TaggedEntities.TakeWrittenProfileName(text, tagged, profileNames);
        var entities = tagged
            .Select(e => (e, Profile: e.Forms.Any(f => profileNames.Contains(f, StringComparer.OrdinalIgnoreCase))))
            .OrderByDescending(x => x.Profile).ThenByDescending(x => x.e.Mentions).Take(MaxEntities).ToList();
        var mentioned = entities.Select(x => x.e).ToList();
        List<bool> profile = [.. entities.Select(x => x.Profile)];
        var (best, roster) = Events(text, mentioned, profile, reader, tableRows, pooled: evidence is not null);
        // A document the paired evidence cannot read gets the reading it would have without it.
        if (evidence is not null && !PairedEvidenceReading.Revise(best, roster, log!.Answers, taggedNames, profileNames.Count > 0, new(model, evidence, bounds)))
            best = Events(text, mentioned, profile, model, tableRows, pooled: false).Best;
        return new NewsModelReadout(model.Version, entities.Select((x, i) => new NewsModelEntity(x.e.Name, x.e.Forms.Where(f => f != x.e.Name).ToList(),
            IsOrganisation(x.e.Role), Party(x.e.Role), x.Profile, x.e.Mentions, best[i].Ordered(),
            IsOrganisation(x.e.Role) ? [] : NewsIdentifiers.Read(text, x.e.Forms))).ToList());
    }

    private static (List<EventAnswers.ListedEvents> Best, EventRoster Roster) Events(string text, List<TaggedEntity> mentioned, IReadOnlyList<bool> profile,
        INewsModel model, IReadOnlyList<DefendantRow>? tableRows, bool pooled)
    {
        var sentences = EventQuestions.Sentences(text);
        var release = EventQuestions.IsRelease(sentences);
        var asked = EventQuestions.Asked(sentences, mentioned, release).Take(EventQuestions.MaxClassifications).ToList();
        var table = EventQuestions.TableQuestions(text, mentioned, tableRows).Distinct().Take(EventQuestions.MaxClassifications - asked.Count).ToList();
        var defendants = CourtOrder.Defendants(sentences, mentioned, release);
        // Every check needs a model that says whether a short input fits uncropped; the prose checks also skip a court's
        // release and a text with parsed rows.
        var fits = model.EventInputFits;
        var proseFits = !release && tableRows is not { Count: > 0 } ? fits : null;

        var answers = EventEvidence.Read(model, text, asked);
        // The paired evidence pools the answers of repeated sentences here only; the checks below read them unpooled.
        var best = EventAnswers.Said(mentioned, asked, pooled ? RepeatedSentences.Pool(asked, answers) : answers, defendants, release).Select(d => d.Listed()).ToList();
        var read = table.Count == 0 ? [] : model.Events(text, [.. table.Select(x => (x.Form, x.Quote))]);
        foreach (var (q, labels) in table.Zip(read).Take(read.Count == table.Count ? table.Count : 0)) best[q.Entity].KeepStronger(labels, q.Quote);
        if (fits is not null) new EventOwnership(text, model, fits, EventQuestions.MaxClassifications - asked.Count - table.Count).Check(sentences, mentioned, asked, answers, best);
        if (proseFits is not null) CheckProse(sentences, mentioned, asked, answers, best, proseFits);
        foreach (var b in best) ListedEventRules.DropFiledAppeal(b, release);
        foreach (var (i, steps) in CourtOrderSteps.Order(sentences, mentioned, defendants)) CourtOrderSteps.KeepOrdered(best[i], steps);
        return (best, new EventRoster(text, mentioned, sentences, asked, answers, release, profile, tableRows is { Count: > 0 }));
    }

    // Checks that ask the model nothing more; split bail is read in reports, not in judgments.
    private static void CheckProse(List<string> sentences, List<TaggedEntity> mentioned, List<EventQuestions.Question> asked,
        IReadOnlyList<IReadOnlyDictionary<string, float>> answers, List<EventAnswers.ListedEvents> best, Func<string, string, bool> fits)
    {
        var judgment = CourtOrder.Heading(sentences) >= 0;
        AttributionChecks.CheckAttribution(mentioned, asked, answers, best, fits, judgment);
        if (!judgment) SeparateBail.Check(mentioned, asked, answers, best, fits);
        CountedDetention.Check(sentences, mentioned, asked, answers, best, fits);
    }
}
