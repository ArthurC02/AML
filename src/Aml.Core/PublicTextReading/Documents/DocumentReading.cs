using Aml.Core.PublicTextReading.Ages;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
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
}

public enum PublicationSource { Metadata, Text, Missing, UpdateDate }

public sealed record PageFetch(string? FinalUrl, string? MediaType, string? ContentHash, string? Title, string? Text, string? Problem = null, bool Retryable = false,
    PartialDate? PublishedOn = null, PublicationSource PublishedOnSource = PublicationSource.Missing, IReadOnlyList<DefendantRow>? TableRows = null);

public sealed record DocumentReading(IReadOnlyList<DocumentPerson> Persons, IReadOnlyList<DocumentEvent> OtherEvents, NewsModelReadout? Model, PageJudgment? PageJudgment = null);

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

public sealed record DocumentMention(int At, int Length);

public sealed record DocumentIdentifier(NewsIdentifierKind Kind, string? Text, string? Number, int? At);

public sealed record DocumentEvent(NewsEvent Event, int? At);

public static class DocumentReadings
{
    private const int MaxOccurrences = 1000;

    public static DocumentReading Read(DocumentId documentId, string text, INewsModel? model, IReadOnlyList<IStageReader> stageReaders, IReadOnlyList<DefendantRow>? tableRows = null,
        PartialDate? publishedOn = null, DateOnly? asOf = null, JudgmentId? judgmentId = null)
    {
        text = TextFolding.ForReading(text);
        var (people, digestEvents, eventsAt, readout, mentions) = NewsDigests.Read(text, [], model, tableRows, publishedOn, asOf);
        var located = digestEvents.Select((e, i) => new DocumentEvent(e, eventsAt[i])).ToList();
        var found = people.Zip(mentions, (p, spans) => new FoundPerson(p.Name, spans, p.Roles, p.Party, p.Identifiers,
                [.. located.Where(e => e.Event.Actor == p.Name)], PersonReadBy.RuleRead))
            .Concat(ModelPersons(text, readout, mentions))
            .ToList();
        var persons = found.Select((f, i) => ReadPerson(ProfileKey.DocumentPerson(documentId, i + 1, judgmentId), text, stageReaders, f)).ToList();
        var named = persons.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        return new DocumentReading(persons, [.. located.Where(e => e.Event.Actor is null || !named.Contains(e.Event.Actor))], readout);
    }

    private sealed record FoundPerson(string Name, IReadOnlyList<(int At, int Length)> Spans, IReadOnlyList<string> Roles, NewsParty? Party,
        IReadOnlyList<NewsIdentifier> Identifiers, IReadOnlyList<DocumentEvent> Events, PersonReadBy ReadBy);

    private static List<FoundPerson> ModelPersons(string text, NewsModelReadout? readout, IEnumerable<IEnumerable<(int At, int Length)>> ruleMentions)
    {
        var taken = ruleMentions.SelectMany(s => s).ToList();
        var entities = (readout?.Entities ?? []).Where(e => !e.Organisation).ToList();
        var spansOf = new List<(int At, int Length)>[entities.Count];
        var modelTaken = new List<(int At, int Length)>();
        foreach (var i in Enumerable.Range(0, entities.Count).OrderByDescending(i => entities[i].OtherForms.Append(entities[i].Name).Max(f => f.Length)))
            modelTaken.AddRange(spansOf[i] = Occurrences(text, [entities[i].Name, .. entities[i].OtherForms], taken, modelTaken));
        return [.. Enumerable.Range(0, entities.Count).Where(i => spansOf[i].Count > 0)
            .Select(i => new FoundPerson(entities[i].Name, spansOf[i], [], entities[i].Party, entities[i].Identifiers, [], PersonReadBy.ModelRead))];
    }

    private static DocumentPerson ReadPerson(ProfileKey key, string text, IReadOnlyList<IStageReader> stageReaders, FoundPerson found)
    {
        var spans = found.Spans;
        var forms = spans.Select(m => text.Substring(m.At, m.Length)).Distinct(StringComparer.Ordinal).ToList();
        var ((stage, basis), codes, readers) = NewsStages.Read([text], forms, stageReaders);
        return new DocumentPerson(key, found.Name, forms, found.Roles, found.Party, [.. spans.Select(m => new DocumentMention(m.At, m.Length))],
            [.. found.Identifiers.Select(id => new DocumentIdentifier(id.Kind, id.Text, id.Number, Locate(text, id.Text, spans)))],
            StatedAges.FindStatedAge(text, forms),
            [.. Stated(found.Identifiers, NewsIdentifierKind.BirthDate).Select(NewsBirthDates.Parse).OfType<PartialDate>().Distinct()],
            StatedGender(found.Identifiers), stage, basis, readers, codes, found.Events, found.ReadBy);
    }

    private static Gender? StatedGender(IReadOnlyList<NewsIdentifier> identifiers) =>
        Stated(identifiers, NewsIdentifierKind.Gender).Select(t => t[0]).Where(c => c is IdentifierWords.Male or IdentifierWords.Female).Distinct().ToList() is [var g] ? (g == IdentifierWords.Male ? Gender.Male : Gender.Female) : null;

    private static List<(int At, int Length)> Occurrences(string text, IEnumerable<string> forms, List<(int At, int Length)> taken, List<(int At, int Length)> skip)
    {
        static bool Overlaps((int At, int Length) a, (int At, int Length) b) => a.At < b.At + b.Length && b.At < a.At + a.Length;
        var places = forms.Where(f => f.Length > 0).Distinct(StringComparer.Ordinal).OrderByDescending(f => f.Length)
            .SelectMany(form => Places(text, form).Take(MaxOccurrences), (form, at) => (At: at, form.Length)).ToList();
        if (places.Exists(place => taken.Exists(t => Overlaps(t, place)))) return [];
        var found = new List<(int At, int Length)>();
        bool Free((int At, int Length) place) => !skip.Exists(t => Overlaps(t, place)) && !found.Exists(f => Overlaps(f, place));
        foreach (var place in places.Where(Free))
            found.Add(place);
        return [.. found.OrderBy(f => f.At)];
    }

    private static IEnumerable<int> Places(string text, string form)
    {
        for (var at = text.IndexOf(form, StringComparison.Ordinal); at >= 0; at = text.IndexOf(form, at + form.Length, StringComparison.Ordinal))
            yield return at;
    }

    public static (PartialDate? On, PublicationSource Source) Published(PageFetch fetched, DateTimeOffset fetchedAt) =>
        fetched is { PublishedOn: { } on, PublishedOnSource: not PublicationSource.Missing }
        && on.Year >= PartialDate.EarliestPublication
        && new DateOnly(on.Year, on.Month ?? 1, on.Day ?? 1) <= DateOnly.FromDateTime(fetchedAt.UtcDateTime.AddHours(14))
            ? (on, fetched.PublishedOnSource) : (null, PublicationSource.Missing);

    public static bool StageAnswerMissing(DocumentReading reading) => reading.Persons.Any(p => p.StageReasonCodes.Contains(StageVote.ReaderNoAnswer));

    public static DocumentRecord Summary(DocumentRecord document) => document with
    {
        Text = null,
        Model = null,
        OtherEvents = document.OtherEvents is null ? null : [],
        Persons = document.Persons?.Select(p => p with { Identifiers = [], StatedAge = null, StatedBirthDates = [], StatedGender = null, StageReaders = null, Events = [] }).ToList(),
    };

    private static IEnumerable<string> Stated(IReadOnlyList<NewsIdentifier> identifiers, NewsIdentifierKind kind) =>
        identifiers.Where(i => i.Kind == kind && !string.IsNullOrEmpty(i.Text)).Select(i => i.Text!);

    private static int? Locate(string text, string? value, IReadOnlyList<(int At, int Length)> spans) =>
        string.IsNullOrEmpty(value) ? null : NearestOccurrence(text, value, spans);

    private static int? NearestOccurrence(string text, string value, IReadOnlyList<(int At, int Length)> spans)
    {
        (int? At, int Distance) best = (null, int.MaxValue);
        var at = text.IndexOf(value, StringComparison.Ordinal);
        for (var n = 0; at >= 0 && n < MaxOccurrences; n++, at = text.IndexOf(value, at + 1, StringComparison.Ordinal))
            best = Distance(at, spans) is var d && d < best.Distance ? (at, d) : best;
        return best.At;
    }

    private static int Distance(int at, IReadOnlyList<(int At, int Length)> spans)
    {
        var nearest = int.MaxValue;
        foreach (var m in spans) nearest = Math.Min(nearest, Math.Abs(at - m.At));
        return nearest;
    }
}
