using System.ComponentModel;
using Aml.Core.Assessment;
using Aml.Core.Identity;
using Aml.Core.NameStatistics;
using Aml.Core.Pages;
using Aml.Core.Retrieval;
using Aml.Core.Screening;
using Aml.Core.Screening.Stage;
using Aml.Core.Subjects;

namespace Aml.Core.Cases;

/// <param name="NewsByProfileId">Every attached news item of a Profile, in file order (新聞資訊_, then 新聞資訊1_, 新聞資訊2_ …).</param>
/// <param name="Retrieved">The list search the Case asked for, as pinned with its input (<see cref="ListSearch"/>); null when it asked for none.</param>
/// <param name="FoundPageIds">The ids of the <paramref name="Pages"/> the grounding search found (<see cref="PageSnapshots.FoundFileName"/>):
/// their persons are screened with retrieval mode SOURCE_SEARCH; null when none.</param>
/// <param name="RequestedPages">The URLs the Case was given (pageUrls), as pinned with its input (<see cref="Cases.RequestedPages"/>); null when none.</param>
public sealed record CaseInput(
    ScreenedSubject Subject,
    IReadOnlyList<CandidateRow> Rows,
    IReadOnlyDictionary<string, SourceProfile> Profiles,
    IReadOnlyDictionary<string, IReadOnlyList<NewsItem>> NewsByProfileId,
    IReadOnlyList<ImportedDecision> ImportedDecisions,
    IReadOnlyDictionary<string, string>? SourceHashes = null,
    IReadOnlyList<PageRecord>? Pages = null,
    ListSearchSnapshot? Retrieved = null,
    IReadOnlyList<string>? FoundPageIds = null,
    IReadOnlyList<RequestedPage>? RequestedPages = null);

public sealed record HitResult(
    [property: Description("名單（讀入時的結構化內容）")] SourceProfile Profile,
    [property: Description("疑似名單表中合併為此 hit 的列數；收到網頁的人物（WEB:）與只由名單搜尋找到的名單為 0")] int CandidateRows,
    [property: Description("名單條件")] IReadOnlyList<SourceCondition> Conditions,
    [property: Description("身分判斷與證據")] IdentityResult Identity,
    [property: Description("此組合的對外結果")] ScreeningAssessment PairResult,
    [property: Description("複核優先序")] ReviewPriority? ReviewPriority,
    [property: Description("對外結果的理由碼")] IReadOnlyList<string> PairReasonCodes,
    [property: Description("第 22 條建議，僅供參考")] DispositionRecommendation Disposition);

public sealed record CaseAnalysis(
    [property: Description("每筆名單一個 hit")] IReadOnlyList<HitResult> Hits,
    [property: Description("缺名單資料，或名單搜尋超過 100 筆上限，而無法評估的名單鍵；有任何一筆時 revision 不完整")] IReadOnlyList<string> NotEvaluatedProfiles,
    [property: Description("自輸入檔讀入的舊決定")] IReadOnlyList<ImportedDecision> ImportedDecisions,
    [property: Description("分析所用的收到網頁：每頁每個人與受檢對象姓名的比對，候選人與非候選人都列出；沒有網頁時省略")] IReadOnlyList<PageScreening>? Pages = null,
    [property: Description("名單搜尋（searchList）找到的候選名單與途徑；案件未要求搜尋時省略")] IReadOnlyList<RetrievedProfile>? Retrieved = null,
    [property: Description("案件收到的網址（pageUrls）：每頁的編號、狀態與用途，依收到的順序；案件未給網址時省略")] IReadOnlyList<RequestedPage>? RequestedPages = null)
{
    [property: Description("儲存格式版本")]
    public int SchemaVersion { get; init; } = CaseJson.SchemaVersion;
}

public static class CaseAnalyzer
{
    /// <param name="asOf">The analysis date (whether a PEP's roles have all ended, a stated age, a document's age). A service
    /// that stores the analysis passes its own clock's date; the analysis never reads the machine's clock.</param>
    /// <param name="stageReaders">The configured stage models that vote with the rules on the stage in attached news; none: the rules alone.</param>
    /// <param name="nameFrequency">The countries with name statistics and their configured numbers (the direct name and birth match); the defaults when null.</param>
    /// <param name="matchWeight">The match weight's parameter set (Identity:FellegiSunterParameters); the default set when null.</param>
    public static CaseAnalysis Analyze(CaseInput input, DateOnly asOf, IReadOnlyList<IStageReader>? stageReaders = null,
        NameFrequencyPolicy? nameFrequency = null, FellegiSunterParameters? matchWeight = null) =>
        Analyze(input, asOf, new NewsReadings(stageReaders, null), new IdentityRules(nameFrequency, matchWeight));

    /// <summary>
    /// As <see cref="Analyze(CaseInput, DateOnly, IReadOnlyList{IStageReader}?, NameFrequencyPolicy?, FellegiSunterParameters?)"/>,
    /// from the stage reading of each Profile's attached news made elsewhere (<see cref="NewsStageReading.Read"/>): no stage
    /// reader is asked.
    /// </summary>
    /// <param name="stageReadings">The reading of each Profile with attached news and an ADVERSE_MEDIA condition, by Profile id
    /// (the only ones that use it; any other reading is ignored); that each was read from that Profile's items and names is
    /// trusted, not checked.</param>
    /// <exception cref="ArgumentException">A Profile with attached news decides an ADVERSE_MEDIA condition and has no reading.</exception>
    public static CaseAnalysis Analyze(CaseInput input, DateOnly asOf, IReadOnlyDictionary<string, NewsStageReading> stageReadings,
        NameFrequencyPolicy? nameFrequency = null, FellegiSunterParameters? matchWeight = null) =>
        Analyze(input, asOf, new NewsReadings(null, stageReadings), new IdentityRules(nameFrequency, matchWeight));

    /// <summary>
    /// The stage readings the analysis of <paramref name="input"/> takes, one request per list Profile with attached news and
    /// an ADVERSE_MEDIA condition (<see cref="SourceConditions.TakesNewsReading"/>), in the order the analysis reads them: the
    /// table's Profiles, then the list search's other candidates. A received page's persons are not asked: their stage is
    /// stored with the page. The same Profile is read once: one request per Profile id, where it first occurs, and every hit
    /// of that Profile (a candidate the list search gives twice) takes that one reading, so the keys are distinct.
    /// </summary>
    public static IReadOnlyList<NewsStageRequest> StageReadingRequests(CaseInput input) =>
        [.. ListHits(input).Hits.DistinctBy(h => h.ProfileId, StringComparer.Ordinal).Select(h => (h.ProfileId, Profile: input.Profiles[h.ProfileId], News: input.NewsByProfileId.GetValueOrDefault(h.ProfileId) ?? [], h.Rows))
            .Where(h => h.News.Count > 0 && SourceConditions.TakesNewsReading(h.Profile, IsRca(h.Rows), Flags(h.Rows)))
            .Select(h => new NewsStageRequest(h.ProfileId, [.. h.News.Select(n => n.Text)], h.Profile.Names, [.. h.News.Select(n => n.PublishedOn)]))];

    /// <summary>
    /// The requests of a port that reads the digests with the stage (<see cref="INewsStageReadings.ReadsDigests"/>): those of
    /// <see cref="StageReadingRequests"/>, which also give their Profiles' digests; then one <see cref="NewsStageRequest.DigestOnly"/>
    /// request for every other list hit Profile with news (no ADVERSE_MEDIA condition reads it), in hit order; then, for every
    /// pinned page, in the Case's page order, one <see cref="NewsStageRequest.DigestOnly"/> request for EACH person of the page,
    /// in the page's order, under its WEB: key (<see cref="CaseNews.ReadingKey"/>), with the page's text and that person's own
    /// names. No key is asked twice.
    /// </summary>
    /// <remarks>
    /// Invariant (docs/domain/contexts-and-boundaries.md#list-data-that-leaves-with-a-case): the pages' requests are a function
    /// of the Case's pinned pages alone. Every pinned page is asked, and every person of it, whether or not anyone on it
    /// resembled the customer: neither which page, nor which person, nor which firm did is sent (nothing is asked for a firm),
    /// and the bank picks the hit persons' digests from the answer on its own side (the answers for the others are not used).
    /// </remarks>
    public static IReadOnlyList<NewsStageRequest> NewsReadingRequests(CaseInput input)
    {
        var staged = StageReadingRequests(input);
        var asked = staged.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        var lists = ListHits(input).Hits.Select(h => input.Profiles[h.ProfileId]).Select(p => (Key: CaseNews.ReadingKey(p), News: CaseNews.Of(input, p), p.Names))
            .Where(x => x.News.Count > 0 && asked.Add(x.Key))
            .Select(x => new NewsStageRequest(x.Key, [.. x.News.Select(n => n.Text)], x.Names, [.. x.News.Select(n => n.PublishedOn)], DigestOnly: true)).ToList();
        var pages = (input.Pages ?? [])
            .SelectMany(page => (page.Persons ?? []).Select(person => (Person: person, News: PageCandidates.News(page, person), PageCandidates.Profile(person).Names)))
            // A person written only in masked forms has no name to read the text for (and is never a candidate): not asked.
            .Where(x => x.Names.Count > 0 && asked.Add(x.Person.ProfileKey))
            .Select(x => new NewsStageRequest(x.Person.ProfileKey, [x.News.Text], x.Names, [x.News.PublishedOn], DigestOnly: true));
        return [.. staged, .. lists, .. pages];
    }

    /// <summary>The Profile of each hit the analysis of <paramref name="input"/> makes, in hit order, without deciding anything.</summary>
    public static IReadOnlyList<SourceProfile> HitProfiles(CaseInput input) =>
        [.. ListHits(input).Hits.Select(h => input.Profiles[h.ProfileId]), .. PageHits(input, Screen(input)).Select(x => PageCandidates.Profile(x.Person)),
            .. FirmHits(input, Screen(input)).Select(x => x.Profile)];

    private static CaseAnalysis Analyze(CaseInput input, DateOnly asOf, NewsReadings readings, IdentityRules rules)
    {
        var today = asOf;
        var (listed, notEvaluated) = ListHits(input);
        var hits = listed.Select(h => Hit(input, h.ProfileId, h.Rows, today, readings, rules)).ToList();
        var pages = Screen(input);
        hits.AddRange(PageHits(input, pages).Select(x => PageHit(input, x.Page, x.Person, today, rules)));
        hits.AddRange(FirmHits(input, pages).Select(x => FirmHit(input, x.Page, x.Profile, today, rules)));
        return new CaseAnalysis(hits, notEvaluated, input.ImportedDecisions, pages, input.Retrieved?.Candidates, input.RequestedPages);
    }

    // The list Profiles that are hits, in hit order, and the keys of those not evaluated.
    private static (List<(string ProfileId, IReadOnlyList<CandidateRow> Rows)> Hits, List<string> NotEvaluated) ListHits(CaseInput input)
    {
        var rowsByProfile = input.Rows.GroupBy(r => r.ProfileId).ToList();
        var hits = rowsByProfile.Where(g => input.Profiles.ContainsKey(g.Key)).Select(g => (g.Key, (IReadOnlyList<CandidateRow>)[.. g])).ToList();
        var notEvaluated = rowsByProfile.Where(g => !input.Profiles.ContainsKey(g.Key)).Select(g => ProfileKeys.KeyOf(g.Key)).ToList();
        // The list search's candidates (INDEX_SEARCH): one in the table is that table hit; any other is a hit of its own, up to
        // the limit; one without its Profile file, or past the limit, is not evaluated, never dropped.
        var inTable = rowsByProfile.Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var (candidate, at) in (input.Retrieved?.Candidates ?? []).Select((c, i) => (c, i)).Where(x => !inTable.Contains(x.c.ProfileId)))
        {
            if (at < ProfileIndex.MaxCandidates && input.Profiles.ContainsKey(candidate.ProfileId))
                hits.Add((candidate.ProfileId, []));
            else notEvaluated.Add(candidate.ProfileKey);
        }
        return (hits, notEvaluated);
    }

    // A pinned page's persons, screened by name (SOURCE_PAGE, or SOURCE_SEARCH for a page the grounding search found): each
    // candidate is a hit, read from the pinned page.
    private static List<PageScreening>? Screen(CaseInput input) => input.Pages?.Select(p => PageCandidates.Screen(input.Subject, p,
        input.FoundPageIds?.Contains(p.PageId) == true ? RetrievalMode.SourceSearch : RetrievalMode.SourcePage)).ToList();

    private static IEnumerable<(PageRecord Page, PagePerson Person)> PageHits(CaseInput input, List<PageScreening>? pages) =>
        (input.Pages ?? []).Zip(pages ?? []).SelectMany(x => x.First.Persons!.Zip(x.Second.Persons).Where(p => p.Second.Candidate).Select(p => (x.First, p.First)));

    // The firms a page's judgment names that are candidates for a legal-person subject, after every page person, in page order.
    // One a page at most: the agreeing parties of a page are one candidate (PageCandidates.Screen).
    private static IEnumerable<(PageRecord Page, SourceProfile Profile)> FirmHits(CaseInput input, List<PageScreening>? pages) =>
        (input.Pages ?? []).Zip(pages ?? []).SelectMany(x => (x.Second.Firms ?? []).Where(f => f.Candidate).Select(f => (x.First, PageCandidates.FirmProfile(x.Second.Firms!, f))));

    private static bool IsRca(IReadOnlyList<CandidateRow> rows) => rows.Any(r => r.IsRca);

    private static ListFlags Flags(IReadOnlyList<CandidateRow> rows) => ListFlags.Merge(rows.Select(r => r.Flags ?? ListFlags.None));

    // The configured numbers the identity decision reads, passed together.
    private sealed record IdentityRules(NameFrequencyPolicy? NameFrequency, FellegiSunterParameters? MatchWeight);

    // Where the attached news' stage readings come from: read here with these stage readers, or made elsewhere (by Profile id).
    private sealed record NewsReadings(IReadOnlyList<IStageReader>? StageReaders, IReadOnlyDictionary<string, NewsStageReading>? Made);

    /// <param name="rows">The Profile's candidate table rows; none for a Profile only the list search found (not RCA, no list flags).</param>
    private static HitResult Hit(CaseInput input, string profileId, IReadOnlyList<CandidateRow> rows, DateOnly today, NewsReadings stageReadings,
        IdentityRules rules)
    {
        var profile = input.Profiles[profileId];
        var news = input.NewsByProfileId.GetValueOrDefault(profileId) ?? [];
        var (isRca, flags) = (IsRca(rows), Flags(rows));
        var reading = stageReadings.Made?.GetValueOrDefault(profileId);
        var conditions = stageReadings.Made is null
            ? SourceConditions.DetermineWithNews(profile, isRca, [.. news.Select(n => n.Text)], flags, today, stageReadings.StageReaders)
            : SourceConditions.DetermineFromReading(profile, isRca, news.Count == 0 ? null : reading, flags, today);
        // A reading is used only by an ADVERSE_MEDIA condition: required there, and only there.
        if (stageReadings.Made is not null && news.Count > 0 && reading is null && conditions.Any(c => c.Type == ListType.AdverseMedia))
            throw new ArgumentException($"A stage reading is needed for the attached news of {profile.ProfileKey}, which has an ADVERSE_MEDIA condition.", nameof(stageReadings));
        return Pair(input.Subject, profile, rows.Count, conditions, news, today, rules);
    }

    // The stage was read and voted when the page was read; it is taken from the pinned page, so the models are not asked again.
    // The page text's relevance facts are read here, the one text read of the source condition at Case time: the stored page
    // person does not carry them.
    private static HitResult PageHit(CaseInput input, PageRecord page, PagePerson person, DateOnly today, IdentityRules rules)
    {
        var profile = PageCandidates.Profile(person);
        var news = PageCandidates.News(page, person);
        return Pair(input.Subject, profile, 0, SourceConditions.FromPage(person, profile, AmlRelevanceStated.Read(news.Text, profile.Names)), [news], today, rules);
    }

    // A firm the page's judgment names: its condition by a fixed rule from the judgment, the page as its cited source; the
    // identity reads nothing from the page text (no stated age, birth date, gender or identifier is a firm's).
    private static HitResult FirmHit(CaseInput input, PageRecord page, SourceProfile profile, DateOnly today, IdentityRules rules) =>
        Pair(input.Subject, profile, 0, SourceConditions.FromPageJudgment(page.Judgment!), [PageCandidates.News(page, profile.ProfileKey)], today, rules, readNews: false);

    /// <param name="readNews">The identity reads what <paramref name="news"/> states beside the names; false: the news is the hit's source only.</param>
    private static HitResult Pair(ScreenedSubject subject, SourceProfile profile, int rows, IReadOnlyList<SourceCondition> conditions, IReadOnlyList<NewsItem> news,
        DateOnly today, IdentityRules rules, bool readNews = true)
    {
        var identity = IdentityDecisionPolicy.Decide(subject, profile, readNews ? news : [], today, rules.NameFrequency, rules.MatchWeight);
        var pair = AssessmentPolicy.Assess(conditions, identity);
        var disposition = DispositionPolicy.Recommend(subject, profile, conditions, identity, news.Count > 0, today);
        return new HitResult(profile, rows, conditions, identity, pair.Result, pair.Priority, pair.ReasonCodes, disposition);
    }
}
