using Aml.Core.PublicText;
using Aml.Core.Screening.Stage;
using Aml.Core.Shared;

namespace Aml.Core.Pages;

public enum PageStatus { Pending, Read, Refused, Failed }

public sealed record PageRecord(
    string PageId,
    string Url,
    PageStatus Status,
    DateTimeOffset RequestedAt,
    string? JobId,
    string? BatchId,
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
    [property: System.ComponentModel.Description("網頁判斷（只顯示；受檢對象是法人時，所列公司成為候選人並依層級決定其條件）；此主機未設定判斷模型時省略")] PageJudgment? Judgment = null);

/// <summary>UPDATE_DATE: the page states no publication date, only an update date. Never the fetch time.</summary>
public enum PublicationSource { Metadata, Text, Missing, UpdateDate }

/// <summary>Transient: asking again later may help.</summary>
public sealed record PageFetch(string? FinalUrl, string? MediaType, string? ContentHash, string? Title, string? Text, string? Problem = null, bool Transient = false,
    PartialDate? PublishedOn = null, PublicationSource PublishedOnSource = PublicationSource.Missing, IReadOnlyList<DefendantRow>? TableRows = null);

/// <summary>OtherEvents: the events no listed person is the actor of.</summary>
public sealed record PageReading(IReadOnlyList<PagePerson> Persons, IReadOnlyList<PageEvent> OtherEvents, NewsModelReadout? Model, PageJudgment? Judgment = null);

/// <summary>Every value as stated on the page next to the name; nothing here compares it with anyone.</summary>
public sealed record PagePerson(
    string ProfileKey,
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
    PersonReadBy ReadBy);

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

    /// <summary><paramref name="n"/> from 1, in the page's order.</summary>
    public static string PersonKey(string pageId, int n) => $"{WebKeys.Prefix}{pageId}-{n.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <param name="asOf">The fetch date: bounds a written year when the page has no report date.</param>
    public static PageReading Read(string pageId, string text, INewsModel? model, IReadOnlyList<IStageReader> stageReaders, IReadOnlyList<DefendantRow>? tableRows = null,
        PartialDate? publishedOn = null, DateOnly? asOf = null)
    {
        // The reading fold keeps length, so every offset here is one into the stored text.
        text = TextFolding.ForReading(text);
        var (people, digestEvents, eventsAt, readout, mentions) = NewsDigests.Read(text, [], model, tableRows, publishedOn, asOf);
        // At the place the digest read it: two equal quotes keep their own places.
        var located = digestEvents.Select((e, i) => new PageEvent(e, eventsAt[i])).ToList();
        var persons = new List<PagePerson>();
        PagePerson Person(string name, IReadOnlyList<(int At, int Length)> spans, IReadOnlyList<string> roles, NewsParty? party,
            IReadOnlyList<NewsIdentifier> identifiers, IReadOnlyList<PageEvent> events, PersonReadBy readBy)
        {
            var forms = spans.Select(m => text.Substring(m.At, m.Length)).Distinct(StringComparer.Ordinal).ToList();
            var ((stage, basis), codes, readers) = NewsStages.Read([text], forms, stageReaders);
            return new PagePerson(PersonKey(pageId, persons.Count + 1), name, forms, roles, party, [.. spans.Select(m => new PageMention(m.At, m.Length))],
                [.. identifiers.Select(id => new PageIdentifier(id.Kind, id.Text, id.Number, Locate(text, id.Text, spans)))],
                StatedAges.FindStatedAge(text, forms),
                [.. Stated(identifiers, NewsIdentifierKind.BirthDate).Select(NewsBirthDates.Parse).OfType<PartialDate>().Distinct()],
                Stated(identifiers, NewsIdentifierKind.Gender).Select(t => t[0]).Where(c => c is '男' or '女').Distinct().ToList() is [var g] ? (g == '男' ? Gender.Male : Gender.Female) : null,
                stage, basis, readers, codes, events, readBy);
        }
        foreach (var (p, spans) in people.Zip(mentions))
            persons.Add(Person(p.Name, spans, p.Roles, p.Party, p.Identifiers, [.. located.Where(e => e.Event.Actor == p.Name)], PersonReadBy.RuleRead));
        // Longer forms claim their places first, so 陳明 inside 陳明華 is skipped there rather than dropping the other person.
        var taken = mentions.SelectMany(s => s).ToList();
        var entities = (readout?.Entities ?? []).Where(e => !e.Organisation).ToList();
        var spansOf = new List<(int At, int Length)>[entities.Count];
        var modelTaken = new List<(int At, int Length)>();
        foreach (var i in Enumerable.Range(0, entities.Count).OrderByDescending(i => entities[i].OtherForms.Append(entities[i].Name).Max(f => f.Length)))
            modelTaken.AddRange(spansOf[i] = Occurrences(text, [entities[i].Name, .. entities[i].OtherForms], taken, modelTaken));
        for (var i = 0; i < entities.Count; i++)
            if (spansOf[i].Count > 0)
                persons.Add(Person(entities[i].Name, spansOf[i], [], entities[i].Party, entities[i].Identifiers, [], PersonReadBy.ModelRead));
        var named = persons.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        return new PageReading(persons, [.. located.Where(e => e.Event.Actor is null || !named.Contains(e.Event.Actor))], readout);
    }

    // None at all when any place overlaps a rule person's: the rules read that person there.
    private static List<(int At, int Length)> Occurrences(string text, IEnumerable<string> forms, List<(int At, int Length)> taken, List<(int At, int Length)> skip)
    {
        static bool Overlaps((int At, int Length) a, (int At, int Length) b) => a.At < b.At + b.Length && b.At < a.At + a.Length;
        var found = new List<(int At, int Length)>();
        var places = forms.Where(f => f.Length > 0).Distinct(StringComparer.Ordinal).OrderByDescending(f => f.Length)
            .SelectMany(form => Places(text, form).Take(MaxOccurrences), (form, at) => (At: at, form.Length));
        foreach (var place in places)
        {
            if (taken.Exists(t => Overlaps(t, place))) return [];
            if (skip.Exists(t => Overlaps(t, place))) continue;
            if (!found.Exists(f => Overlaps(f, place))) found.Add(place);
        }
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

    // ponytail: the first MaxOccurrences occurrences only (a gender 男 in a long text); an offset from the reader would be exact.
    private static int? Locate(string text, string? value, IReadOnlyList<(int At, int Length)> spans)
    {
        if (string.IsNullOrEmpty(value)) return null;
        (int? At, int Distance) best = (null, int.MaxValue);
        var at = text.IndexOf(value, StringComparison.Ordinal);
        for (var n = 0; at >= 0 && n < MaxOccurrences; n++, at = text.IndexOf(value, at + 1, StringComparison.Ordinal))
            if (Distance(at, spans) is var d && d < best.Distance) best = (at, d);
        return best.At;
    }

    private static int Distance(int at, IReadOnlyList<(int At, int Length)> spans)
    {
        var nearest = int.MaxValue;
        foreach (var m in spans) nearest = Math.Min(nearest, Math.Abs(at - m.At));
        return nearest;
    }
}
