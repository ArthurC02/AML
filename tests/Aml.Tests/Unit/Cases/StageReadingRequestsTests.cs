using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// The stage readings a Case's analysis takes (CaseAnalyzer.StageReadingRequests): one request per list Profile with attached
/// news and an ADVERSE_MEDIA condition, in the analysis's order (the table's Profiles, then the list search's other candidates
/// up to the limit), the same Profile once, so the models are asked exactly what the analysis given the readers asks
/// (watchlist-and-adverse-information.md#flags-and-category, #three-readers; identity-adjudication.md#retrieval-modes). A
/// received page's person is not asked: its stage is stored with the page (external-sources.md#common-path). Invented
/// Profiles and texts.
/// </summary>
[Unit(typeof(CaseAnalyzer))]
public class StageReadingRequestsTests
{
    private static readonly SourceProfile Fraud =
        new(ProfileKey.Of("DJ:1"), null, ["張文華", "Chang Wen-hua"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static readonly ScreenedSubject Subject = new(SubjectRole.Customer, null, ["張文華"], null, null, ["TW"], null, null, null, null, [], []);

    private static NewsItem Item(string id, string text) => new(new(id), null, "標題", "某報", new PartialDate(2026, 5, 20), text);

    private static RetrievedProfile Found(string id) => new(new(id), ProfileKey.Of("DJ:" + id), "張文華", ProfileIndex.ExactAlias);

    // 2: Sanction only, with news; 3: an adverse-news flag NO (ADVERSE_MEDIA NOT_HIT still reads the stage), with news;
    // 1: an adverse category with two items; 4: an adverse category without news. Table order 2, 3, 1, 4.
    private static CaseInput Input()
    {
        var sanction = Fraud with { ProfileKey = ProfileKey.Of("DJ:2"), Names = ["陳志明"], Categories = [new SourceCategory("Sanctions Lists", "")], OfficialList = new("OFAC", "SDN List", "Active", null) };
        var flaggedNo = Fraud with { ProfileKey = ProfileKey.Of("DJ:3"), Names = ["林美玲"] };
        return new(Subject,
            [new("陳志明", new("2"), null, false), new("林美玲", new("3"), null, false, new ListFlags(FlagValue.Missing, FlagValue.Missing, FlagValue.No)),
             new("張文華", new("1"), null, false), new("張文華", new("4"), null, false)],
            new Dictionary<ProfileId, SourceProfile> { [new("1")] = Fraud, [new("2")] = sanction, [new("3")] = flaggedNo, [new("4")] = Fraud with { ProfileKey = ProfileKey.Of("DJ:4") } },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>
            {
                [new("1")] = [Item("1", "檢方今日起訴張文華。"), Item("1", "臺北地方法院今天判處張文華有期徒刑一年。")],
                [new("2")] = [Item("2", "陳志明遭列入制裁名單。")],
                [new("3")] = [Item("3", "林美玲涉嫌詐欺遭搜索。")],
            }, []);
    }

    private sealed class Counting : IStageReader
    {
        public List<(string Text, string Names)> Asked { get; } = [];
        public string Name => StageReaderNames.Classifier;
        public StageAnswer? Read(string text, IReadOnlyList<string> names)
        {
            Asked.Add((text, string.Join('|', names)));
            return null;
        }
    }

    // The requests are what the unchanged analysis given a reader asks it, text by text in order.
    private static IReadOnlyList<NewsStageRequest> AskedAsTheAnalysisAsks(CaseInput input)
    {
        var requests = CaseAnalyzer.StageReadingRequests(input);
        var reader = new Counting();
        _ = CaseAnalyzer.Analyze(input, TestDates.AsOf, [reader]);
        Assert.Equal(requests.SelectMany(r => r.Texts.Select(t => (t, string.Join('|', r.Names)))), reader.Asked);
        return requests;
    }

    [Fact]
    public void Only_list_Profiles_with_news_and_an_ADVERSE_MEDIA_condition_are_asked_in_the_analysis_s_order()
    {
        var requests = AskedAsTheAnalysisAsks(Input());

        Assert.Equal(
            [
                ("3", "林美玲涉嫌詐欺遭搜索。", "林美玲"),
                ("1", "檢方今日起訴張文華。|臺北地方法院今天判處張文華有期徒刑一年。", "張文華|Chang Wen-hua"),
            ],
            requests.Select(r => (r.ReadingKey, string.Join('|', r.Texts), string.Join('|', r.Names))));
    }

    /// <summary>
    /// Table rows: B an adverse category with blank flags (the category keeps its condition), U no category and an
    /// unparseable 負面新聞 (ADVERSE_MEDIA UNKNOWN), R RCA only (Is RCA? YES, no category: an RCA condition alone). The list
    /// search: T (in the table, its table hit), C1 at place 1, N at place 2 without its Profile file, fillers without news,
    /// P at place 100 = ProfileIndex.MaxCandidates (not evaluated). A received page names the customer. All but the fillers
    /// have news.
    /// </summary>
    private static readonly string[] WithNews = ["B", "U", "R", "T", "C1", "N", "P"];

    private static readonly PageId PageId = PageId.Parse("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");

    [Fact]
    public void Candidates_follow_the_table_and_neither_one_past_the_limit_nor_one_without_its_file_nor_a_page_person_is_asked()
    {
        var input = CandidatesInput();

        var requests = AskedAsTheAnalysisAsks(input);

        Assert.Equal(["B", "U", "T", "C1"], requests.Select(r => r.ReadingKey));
        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        Assert.Equal(["DJ:N", "DJ:P"], analysis.NotEvaluatedProfiles.Select(k => k.ToString()));
        Assert.Equal($"WEB:{PageId}-1", analysis.Hits[^1].Profile.ProfileKey.ToString());
        Assert.Equal([ListType.Rca], analysis.Hits.Single(h => h.Profile.ProfileKey.ToString() == "DJ:R").Conditions.Select(c => c.Type));
    }

    /// <summary>
    /// A port that reads the digests too (the platform's) is asked for every hit Profile with news (CaseAnalyzer.NewsReadingRequests,
    /// platform-contract.md#operations): the stage requests first, unchanged, then each other hit Profile with news, read for its
    /// digests only, in hit order: a list Profile no ADVERSE_MEDIA condition reads (Sanction only; RCA only) and a received
    /// page's person (its page as its text, under its WEB: key). A Profile without news, one not evaluated and one the list
    /// search gives twice are not asked, nor asked twice; every request carries its texts' publication dates.
    /// </summary>
    [Fact]
    public void A_port_that_reads_the_digests_is_asked_for_every_hit_Profile_with_news_once()
    {
        var table = CaseAnalyzer.NewsReadingRequests(Input());
        var candidates = CaseAnalyzer.NewsReadingRequests(CandidatesInput());
        var twice = CaseAnalyzer.NewsReadingRequests(new CaseInput(Subject, [], new Dictionary<ProfileId, SourceProfile> { [new("D")] = Fraud with { ProfileKey = ProfileKey.Of("DJ:D") } },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>> { [new("D")] = [Item("D", "陳志明遭列入制裁名單。")] }, [],
            Retrieved: new ListSearchSnapshot(7, [Found("D"), Found("D")])));

        Assert.Equal([("3", false, "林美玲涉嫌詐欺遭搜索。"), ("1", false, "檢方今日起訴張文華。|臺北地方法院今天判處張文華有期徒刑一年。"), ("2", true, "陳志明遭列入制裁名單。")],
            table.Select(r => (r.ReadingKey, r.DigestOnly, string.Join('|', r.Texts))));
        Assert.Equal(["陳志明"], table[2].Names);
        Assert.All(table, r => Assert.All(r.PublishedOn!, d => Assert.Equal(new PartialDate(2026, 5, 20), d)));
        Assert.Equal([("B", false), ("U", false), ("T", false), ("C1", false), ("R", true), ($"WEB:{PageId}-1", true)], candidates.Select(r => (r.ReadingKey, r.DigestOnly)));
        Assert.Equal(["檢方今日起訴張文華。"], candidates[^1].Texts);
        Assert.Equal(["張文華"], candidates[^1].Names);
        Assert.Equal([("D", false)], twice.Select(r => (r.ReadingKey, r.DigestOnly)));
    }

    /// <summary>
    /// The pages' requests (platform-contract.md#operations, readText): a person written only in masked forms has no name to
    /// send and is not asked; a page with no persons read asks nothing; no Profile is asked twice, so a page pinned twice asks
    /// each of its persons once. A Case without pages asks for its list Profiles only.
    /// </summary>
    [Fact]
    public void A_masked_page_person_is_not_asked_and_no_page_person_is_asked_twice()
    {
        var input = CandidatesInput();
        var page = input.Pages![0];
        var masked = page.Persons![0] with { ProfileKey = ProfileKey.Of($"WEB:{PageId}-2"), Name = "王○明", Forms = ["王○明"] };
        var withPersons = page with { Persons = [page.Persons[0], masked] };
        var unread = page with { PageId = PageId.Parse(new string('f', 64)), Persons = null };

        var requests = CaseAnalyzer.NewsReadingRequests(input with { Pages = [withPersons, unread, withPersons] });

        Assert.Equal([("B", false), ("U", false), ("T", false), ("C1", false), ("R", true), ($"WEB:{PageId}-1", true)], requests.Select(r => (r.ReadingKey, r.DigestOnly)));
        Assert.Equal(["B", "U", "T", "C1", "R"], CaseAnalyzer.NewsReadingRequests(input with { Pages = null }).Select(r => r.ReadingKey));
    }

    private static CaseInput CandidatesInput()
    {
        var none = new ListFlags(FlagValue.Missing, FlagValue.Missing, FlagValue.Missing);
        var unparseable = new ListFlags(FlagValue.Missing, FlagValue.Missing, FlagValue.Unparseable);
        var noCategory = Fraud with { Categories = [] };
        var fillers = Enumerable.Range(3, ProfileIndex.MaxCandidates - 3).Select(i => $"F{i:D3}").ToList();
        string[] retrieved = ["T", "C1", "N", .. fillers, "P"];
        var profiles = new Dictionary<ProfileId, SourceProfile>
        {
            [new("B")] = Fraud with { ProfileKey = ProfileKey.Of("DJ:B") },
            [new("U")] = noCategory with { ProfileKey = ProfileKey.Of("DJ:U") },
            [new("R")] = noCategory with { ProfileKey = ProfileKey.Of("DJ:R") },
            [new("T")] = Fraud with { ProfileKey = ProfileKey.Of("DJ:T") },
            [new("C1")] = Fraud with { ProfileKey = ProfileKey.Of("DJ:C1") },
            [new("P")] = Fraud with { ProfileKey = ProfileKey.Of("DJ:P") },
        };
        foreach (var f in fillers) profiles[new(f)] = Fraud with { ProfileKey = ProfileKey.Of("DJ:" + f) };
        const string Person = "張文華";
        var page = new PageRecord(PageId, "https://news.example.test/a/1", PageStatus.Read, new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero), null,
            "https://news.example.test/a/1", "text/html", "詐欺案起訴", new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero), "C0FFEE", "檢方今日起訴張文華。",
            [new(ProfileKey.Of($"WEB:{PageId}-1"), Person, [Person], [], null, [], [], null, [], null, LegalStage.Indicted, StageBasis.Keyword, null, [], [], PersonReadBy.RuleRead)], []);
        return new CaseInput(Subject,
            [new(Person, new("B"), null, false, none), new(Person, new("U"), null, false, unparseable), new(Person, new("R"), null, true), new(Person, new("T"), null, false)],
            profiles,
            WithNews.ToDictionary(id => new ProfileId(id), id => (IReadOnlyList<NewsItem>)[Item(id, $"檢方今日起訴張文華（{id}）。")]),
            [], Pages: [page], Retrieved: new ListSearchSnapshot(7, [.. retrieved.Select(Found)]));
    }

    [Fact]
    public async Task A_candidate_the_list_search_gives_twice_is_read_once_and_both_hits_take_that_reading()
    {
        var ct = TestContext.Current.CancellationToken;
        var input = new CaseInput(Subject, [], new Dictionary<ProfileId, SourceProfile> { [new("D")] = Fraud with { ProfileKey = ProfileKey.Of("DJ:D") } },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>> { [new("D")] = [Item("D", "檢方今日起訴張文華。")] }, [],
            Retrieved: new ListSearchSnapshot(7, [Found("D"), Found("D")]));

        var request = Assert.Single(CaseAnalyzer.StageReadingRequests(input));
        var readings = await new InProcessNewsStageReadings([], TimeProvider.System).ReadAsync([request], TestDates.AsOf, ct);
        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf, readings.ToDictionary(r => r.Key, r => r.Value.Stage!));

        Assert.Equal("D", request.ReadingKey);
        Assert.Equal(2, analysis.Hits.Count);
        Assert.Equal(JsonSerializer.Serialize(analysis.Hits[0].Conditions, AmlJson.Options), JsonSerializer.Serialize(analysis.Hits[1].Conditions, AmlJson.Options));
        var e = await Assert.ThrowsAsync<ArgumentException>(() => new InProcessNewsStageReadings([], TimeProvider.System).ReadAsync([request, request], TestDates.AsOf, ct));
        Assert.Equal("requests", e.ParamName);
    }
}
