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

namespace Aml.Core.PublicTextReading.Pages;

public enum PageStatus { Pending, Read, Refused, Failed }

/// <summary>A public document, whatever its source: a web page, or a court judgment, which alone has a <paramref name="JudgmentId"/>.</summary>
/// <param name="Url">The page's canonical URL; a judgment's public address.</param>
public record PageRecord(
    PageId PageId,
    string Url,
    PageStatus Status,
    DateTimeOffset RequestedAt,
    string? Problem = null,
    string? FinalUrl = null,
    string? MediaType = null,
    string? Title = null,
    DateTimeOffset? FetchedAt = null,
    string? ContentHash = null,
    string? Text = null,
    IReadOnlyList<PagePerson>? Persons = null,
    IReadOnlyList<PageEvent>? OtherEvents = null,
    NewsModelReadout? Model = null,
    PartialDate? PublishedOn = null,
    PublicationSource? PublishedOnSource = null,
    [property: System.ComponentModel.Description("網頁判斷（只顯示；受檢對象是法人時，所列公司成為候選人並依層級決定其條件）；此主機未設定判斷模型時省略")] PageJudgment? Judgment = null,
    [property: System.ComponentModel.Description("裁判書的裁判字號識別碼（法院自己的 id）；網頁省略")] JudgmentId? JudgmentId = null)
{
    [System.ComponentModel.Description("文件來源：WEB_PAGE 網頁，JUDGMENT 裁判書")]
    public DocumentSource Source => JudgmentId is null ? DocumentSource.WebPage : DocumentSource.Judgment;

    [System.ComponentModel.Description("文件鍵，引用此文件時使用：網頁為 WEB:<pageId>，裁判書為 JY:<judgmentId>")]
    public string DocumentKey => DocumentKeys.Of(PageId, JudgmentId);
}

/// <summary>UPDATE_DATE: the page states no publication date, only an update date. Never the fetch time.</summary>
public enum PublicationSource { Metadata, Text, Missing, UpdateDate }

/// <summary>Transient: asking again later may help.</summary>
public sealed record PageFetch(string? FinalUrl, string? MediaType, string? ContentHash, string? Title, string? Text, string? Problem = null, bool Transient = false,
    PartialDate? PublishedOn = null, PublicationSource PublishedOnSource = PublicationSource.Missing, IReadOnlyList<DefendantRow>? TableRows = null);

/// <summary>OtherEvents: the events no listed person is the actor of.</summary>
public sealed record PageReading(IReadOnlyList<PagePerson> Persons, IReadOnlyList<PageEvent> OtherEvents, NewsModelReadout? Model, PageJudgment? Judgment = null);

/// <summary>Every value as stated on the page next to the name; nothing here compares it with anyone.</summary>
public sealed record PagePerson(
    ProfileKey ProfileKey,
    string Name,
    IReadOnlyList<string> Forms,
    IReadOnlyList<string> Roles,
    NewsParty? Party,
    IReadOnlyList<PageMention> Mentions,
    IReadOnlyList<PageIdentifier> Identifiers,
    int? StatedAge,
    IReadOnlyList<PartialDate> StatedBirthDates,
    Gender? StatedGender,
    LegalStage Stage,
    string? StageBasis,
    IReadOnlyList<StageReaderResult>? StageReaders,
    IReadOnlyList<string> StageReasonCodes,
    IReadOnlyList<PageEvent> Events,
    PersonReadBy ReadBy)
{
    // The name key drops them, so 王○明 would read as 王明.
    private static readonly char[] MaskCharacters = TextCharacters.PageNameMasks.ToCharArray();

    /// <summary>The names the person is compared by: each as written, the masked left out.</summary>
    public IReadOnlyList<string> UnmaskedNames() =>
        [.. Forms.Prepend(Name).Where(f => f.Length > 0 && f.IndexOfAny(MaskCharacters) < 0).Distinct(StringComparer.Ordinal)];
}

public enum PersonReadBy { RuleRead, ModelRead }

public sealed record PageMention(int At, int Length);

/// <summary>At: the offset of its text nearest a mention; null when none is found.</summary>
public sealed record PageIdentifier(NewsIdentifierKind Kind, string? Text, string? Number, int? At);

/// <summary>At: null in a record stored without one.</summary>
public sealed record PageEvent(NewsEvent Event, int? At);

/// <summary>Reads a page's text as the Case path reads attached news (external-sources.md#persons); nothing is decided here.</summary>
public static class PageReadings
{
    private const int MaxOccurrences = 1000;

    /// <param name="asOf">The fetch date: bounds a written year when the page has no report date.</param>
    public static PageReading Read(PageId pageId, string text, INewsModel? model, IReadOnlyList<IStageReader> stageReaders, IReadOnlyList<DefendantRow>? tableRows = null,
        PartialDate? publishedOn = null, DateOnly? asOf = null, JudgmentId? judgmentId = null)
    {
        // The reading fold keeps length, so every offset here is one into the stored text.
        text = TextFolding.ForReading(text);
        var (people, digestEvents, eventsAt, readout, mentions) = NewsDigests.Read(text, [], model, tableRows, publishedOn, asOf);
        // At the place the digest read it: two equal quotes keep their own places.
        var located = digestEvents.Select((e, i) => new PageEvent(e, eventsAt[i])).ToList();
        var found = people.Zip(mentions, (p, spans) => new FoundPerson(p.Name, spans, p.Roles, p.Party, p.Identifiers,
                [.. located.Where(e => e.Event.Actor == p.Name)], PersonReadBy.RuleRead))
            .Concat(ModelPersons(text, readout, mentions))
            .ToList();
        var persons = found.Select((f, i) => ReadPerson(ProfileKey.PagePerson(pageId, i + 1, judgmentId), text, stageReaders, f)).ToList();
        var named = persons.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        return new PageReading(persons, [.. located.Where(e => e.Event.Actor is null || !named.Contains(e.Event.Actor))], readout);
    }

    private sealed record FoundPerson(string Name, IReadOnlyList<(int At, int Length)> Spans, IReadOnlyList<string> Roles, NewsParty? Party,
        IReadOnlyList<NewsIdentifier> Identifiers, IReadOnlyList<PageEvent> Events, PersonReadBy ReadBy);

    // Longer forms claim their places first, so 陳明 inside 陳明華 is skipped there rather than dropping the other person.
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

    private static PagePerson ReadPerson(ProfileKey key, string text, IReadOnlyList<IStageReader> stageReaders, FoundPerson found)
    {
        var spans = found.Spans;
        var forms = spans.Select(m => text.Substring(m.At, m.Length)).Distinct(StringComparer.Ordinal).ToList();
        var ((stage, basis), codes, readers) = NewsStages.Read([text], forms, stageReaders);
        return new PagePerson(key, found.Name, forms, found.Roles, found.Party, [.. spans.Select(m => new PageMention(m.At, m.Length))],
            [.. found.Identifiers.Select(id => new PageIdentifier(id.Kind, id.Text, id.Number, Locate(text, id.Text, spans)))],
            StatedAges.FindStatedAge(text, forms),
            [.. Stated(found.Identifiers, NewsIdentifierKind.BirthDate).Select(NewsBirthDates.Parse).OfType<PartialDate>().Distinct()],
            StatedGender(found.Identifiers), stage, basis, readers, codes, found.Events, found.ReadBy);
    }

    private static Gender? StatedGender(IReadOnlyList<NewsIdentifier> identifiers) =>
        Stated(identifiers, NewsIdentifierKind.Gender).Select(t => t[0]).Where(c => c is IdentifierWords.Male or IdentifierWords.Female).Distinct().ToList() is [var g] ? (g == IdentifierWords.Male ? Gender.Male : Gender.Female) : null;

    // None at all when any place overlaps a rule person's: the rules read that person there.
    private static List<(int At, int Length)> Occurrences(string text, IEnumerable<string> forms, List<(int At, int Length)> taken, List<(int At, int Length)> skip)
    {
        static bool Overlaps((int At, int Length) a, (int At, int Length) b) => a.At < b.At + b.Length && b.At < a.At + a.Length;
        var places = forms.Where(f => f.Length > 0).Distinct(StringComparer.Ordinal).OrderByDescending(f => f.Length)
            .SelectMany(form => Places(text, form).Take(MaxOccurrences), (form, at) => (At: at, form.Length)).ToList();
        if (places.Exists(place => taken.Exists(t => Overlaps(t, place)))) return [];
        var found = new List<(int At, int Length)>();
        bool Free((int At, int Length) place) => !skip.Exists(t => Overlaps(t, place)) && !found.Exists(f => Overlaps(f, place));
        // Free reads found as it grows: a place overlapping one kept before it is dropped.
        foreach (var place in places.Where(Free))
            found.Add(place);
        return [.. found.OrderBy(f => f.At)];
    }

    private static IEnumerable<int> Places(string text, string form)
    {
        for (var at = text.IndexOf(form, StringComparison.Ordinal); at >= 0; at = text.IndexOf(form, at + form.Length, StringComparison.Ordinal))
            yield return at;
    }

    /// <summary>The bound is the latest calendar date anywhere at the fetch instant (UTC+14): a page's own time zone is not refused.</summary>
    public static (PartialDate? On, PublicationSource Source) Published(PageFetch fetched, DateTimeOffset fetchedAt) =>
        fetched is { PublishedOn: { } on, PublishedOnSource: not PublicationSource.Missing }
        && on.Year >= PartialDate.EarliestPublication
        && new DateOnly(on.Year, on.Month ?? 1, on.Day ?? 1) <= DateOnly.FromDateTime(fetchedAt.UtcDateTime.AddHours(14))
            ? (on, fetched.PublishedOnSource) : (null, PublicationSource.Missing);

    /// <summary>A job retries before writing.</summary>
    public static bool StageAnswerMissing(PageReading reading) => reading.Persons.Any(p => p.StageReasonCodes.Contains(StageVote.ReaderNoAnswer));

    public static PageRecord Summary(PageRecord page) => page with
    {
        Text = null,
        Model = null,
        OtherEvents = page.OtherEvents is null ? null : [],
        Persons = page.Persons?.Select(p => p with { Identifiers = [], StatedAge = null, StatedBirthDates = [], StatedGender = null, StageReaders = null, Events = [] }).ToList(),
    };

    private static IEnumerable<string> Stated(IReadOnlyList<NewsIdentifier> identifiers, NewsIdentifierKind kind) =>
        identifiers.Where(i => i.Kind == kind && !string.IsNullOrEmpty(i.Text)).Select(i => i.Text!);

    private static int? Locate(string text, string? value, IReadOnlyList<(int At, int Length)> spans) =>
        string.IsNullOrEmpty(value) ? null : NearestOccurrence(text, value, spans);

    // ponytail: the first MaxOccurrences occurrences only (a gender 男 in a long text); an offset from the reader would be exact.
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
