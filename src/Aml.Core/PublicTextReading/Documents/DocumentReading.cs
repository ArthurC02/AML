using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Documents;

public enum DocumentStatus { Pending, Read, Refused, Failed }

public record DocumentRecord(
    DocumentId DocumentId,
    string Url,
    DocumentStatus Status,
    DateTimeOffset RequestedAt,
    string? Problem = null,
    string? FinalUrl = null,
    string? MediaType = null,
    string? Title = null,
    DateTimeOffset? FetchedAt = null,
    string? ContentHash = null,
    string? Text = null,
    IReadOnlyList<DocumentPerson>? Persons = null,
    IReadOnlyList<DocumentEvent>? OtherEvents = null,
    NewsModelReadout? Model = null,
    PartialDate? PublishedOn = null,
    PublicationSource? PublishedOnSource = null,
    [property: System.ComponentModel.Description("網頁判斷（只顯示；受檢對象是法人時，所列公司成為候選人並依層級決定其條件）；此主機未設定判斷模型時省略")] PageJudgment? PageJudgment = null,
    [property: System.ComponentModel.Description("裁判書的裁判字號識別碼（法院自己的 id）；網頁省略")] JudgmentId? JudgmentId = null)
{
    [System.ComponentModel.Description("文件來源：WEB_PAGE 網頁，JUDGMENT 裁判書")]
    public DocumentSource Source => JudgmentId is null ? DocumentSource.WebPage : DocumentSource.Judgment;

    [System.ComponentModel.Description("文件鍵，引用此文件時使用：網頁為 WEB:<documentId>，裁判書為 JY:<judgmentId>")]
    public string DocumentKey => DocumentKeys.Of(DocumentId, JudgmentId);

    public PartialDate? ReportedOn() => PublishedOnSource == PublicationSource.UpdateDate ? null : PublishedOn;

    public bool IsPageAskedFor() => PageUrl.SameArticle(Url, FinalUrl ?? Url);

    public bool OpensOnlyWithLogin() => PageHosts.OpensOnlyWithLogin(Url) || (FinalUrl is { } landed && PageHosts.OpensOnlyWithLogin(landed));

    public DocumentReceipt Receipt() => new(DocumentId, Url, Status, RequestedAt, Problem, FetchedAt);

    public DocumentRecord Summary() => this with
    {
        Text = null,
        Model = null,
        OtherEvents = OtherEvents is null ? null : [],
        Persons = Persons?.Select(p => p with { Identifiers = [], StatedAge = null, StatedBirthDates = [], StatedGender = null, StageReaders = null, Events = [] }).ToList(),
    };
}

public enum PublicationSource { Metadata, Text, Missing, UpdateDate }

public sealed record PageFetch(string? FinalUrl, string? MediaType, string? ContentHash, string? Title, string? Text, string? Problem = null, bool Retryable = false,
    PartialDate? PublishedOn = null, PublicationSource PublishedOnSource = PublicationSource.Missing, IReadOnlyList<DefendantRow>? TableRows = null)
{
    public (PartialDate? On, PublicationSource Source) Published(DateTimeOffset fetchedAt) =>
        PublishedOn is { } on && PublishedOnSource != PublicationSource.Missing && on.Year >= PartialDate.EarliestPublication
        && new DateOnly(on.Year, on.Month ?? 1, on.Day ?? 1) <= DateOnly.FromDateTime(fetchedAt.UtcDateTime.AddHours(14))
            ? (on, PublishedOnSource) : (null, PublicationSource.Missing);
}

public sealed record DocumentToRead(DocumentId DocumentId, string Text, IReadOnlyList<DefendantRow>? TableRows = null, PartialDate? PublishedOn = null, DateOnly? AsOf = null,
    JudgmentId? JudgmentId = null);

public sealed record DocumentReading(IReadOnlyList<DocumentPerson> Persons, IReadOnlyList<DocumentEvent> OtherEvents, NewsModelReadout? Model, PageJudgment? PageJudgment = null)
{
    public bool StageAnswerMissing() => Persons.Any(p => p.StageReasonCodes.Contains(StageVote.ReaderNoAnswer));
}

public sealed record DocumentPerson(
    ProfileKey ProfileKey,
    string Name,
    IReadOnlyList<string> Forms,
    IReadOnlyList<string> Roles,
    NewsParty? Party,
    IReadOnlyList<DocumentMention> Mentions,
    IReadOnlyList<DocumentIdentifier> Identifiers,
    int? StatedAge,
    IReadOnlyList<PartialDate> StatedBirthDates,
    Gender? StatedGender,
    LegalStage Stage,
    string? StageBasis,
    IReadOnlyList<StageReaderResult>? StageReaders,
    IReadOnlyList<string> StageReasonCodes,
    IReadOnlyList<DocumentEvent> Events,
    PersonReadBy ReadBy)
{
    private static readonly char[] MaskCharacters = TextCharacters.PageNameMasks.ToCharArray();

    public IReadOnlyList<string> UnmaskedNames() =>
        [.. Forms.Prepend(Name).Where(f => f.Length > 0 && f.IndexOfAny(MaskCharacters) < 0).Distinct(StringComparer.Ordinal)];
}

public enum PersonReadBy { RuleRead, ModelRead }

public sealed record DocumentIdentifier(NewsIdentifierKind Kind, string? Text, string? Number, int? At);

public sealed record DocumentEvent(NewsEvent Event, int? At);

public sealed record DocumentFindings(DocumentToRead Document, IReadOnlyList<FoundPerson> Persons, IReadOnlyList<DocumentEvent> Events, NewsModelReadout? Model)
{
    public IReadOnlyList<PersonNews> News { get; } = [.. Persons.Select(p => p.News(Document.Text))];

    public DocumentReading Read(IReadOnlyList<PersonNews> answered)
    {
        var persons = Persons.Select((p, i) => p.Read(ProfileKey.DocumentPerson(Document.DocumentId, i + 1, Document.JudgmentId), answered[i])).ToList();
        var named = persons.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        return new(persons, [.. Events.Where(e => e.Event.Actor is null || !named.Contains(e.Event.Actor))], Model);
    }
}

public static class DocumentReadings
{
    public static DocumentFindings Find(DocumentToRead document, INewsModel? model)
    {
        var news = new NewsText(document.Text, document.PublishedOn, document.AsOf);
        var (text, (people, events)) = (news.Text.Written, NewsDigests.Build(news, []));
        var readout = model is null ? null : NewsModelReading.Read(new DocumentText(text, document.TableRows), [], model);
        var located = events.ConvertAll(e => new DocumentEvent(e.Event, e.At));
        var found = people.Select(p => new FoundPerson(p.Person.Name, p.Mentions, p.Person.Roles, p.Person.Party, p.Person.Identifiers,
                [.. located.Where(e => e.Event.Actor == p.Person.Name)], PersonReadBy.RuleRead))
            .Concat(ModelPersons(news.Text, readout, people.Select(p => p.Mentions)));
        return new(document with { Text = text }, [.. found], located, readout);
    }

    private static List<FoundPerson> ModelPersons(WrittenText text, NewsModelReadout? readout, IEnumerable<IEnumerable<DocumentMention>> ruleMentions)
    {
        var taken = ruleMentions.SelectMany(s => s).ToList();
        var bylines = NewsNames.Bylines(text.Read);
        var entities = (readout?.Entities ?? []).Where(e => !e.Organisation).ToList();
        var spansOf = new List<DocumentMention>[entities.Count];
        var modelTaken = new List<DocumentMention>();
        foreach (var i in Enumerable.Range(0, entities.Count).OrderByDescending(i => entities[i].OtherForms.Append(entities[i].Name).Max(f => f.Length)))
        {
            var places = Places(text.Written, [entities[i].Name, .. entities[i].OtherForms]).FindAll(place => !bylines.Exists(b => Overlaps(b, place)));
            spansOf[i] = places.Exists(place => taken.Exists(t => Overlaps(t, place))) ? [] : Free(places, modelTaken);
            modelTaken.AddRange(spansOf[i]);
        }
        return [.. Enumerable.Range(0, entities.Count).Where(i => spansOf[i].Count > 0)
            .Select(i => new FoundPerson(entities[i].Name, spansOf[i], [], entities[i].Party, entities[i].Identifiers, [], PersonReadBy.ModelRead))];
    }

    private static bool Overlaps(DocumentMention a, DocumentMention b) => a.At < b.At + b.Length && b.At < a.At + a.Length;

    private static List<DocumentMention> Places(string text, IEnumerable<string> forms) =>
        forms.Where(f => f.Length > 0).Distinct(StringComparer.Ordinal).OrderByDescending(f => f.Length)
            .SelectMany(form => SentenceText.Occurrences(text, form, StringComparison.Ordinal).Take(FoundPerson.MaxOccurrences), (form, at) => new DocumentMention(at, form.Length)).ToList();

    private static List<DocumentMention> Free(List<DocumentMention> places, List<DocumentMention> taken)
    {
        var free = new List<DocumentMention>();
        foreach (var place in places.Where(p => !taken.Exists(t => Overlaps(t, p)) && !free.Exists(f => Overlaps(f, p)))) free.Add(place);
        return [.. free.OrderBy(f => f.At)];
    }
}
