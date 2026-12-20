using System.ComponentModel;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases;

/// <param name="NewsByProfileId">In file order (新聞資訊_, then 新聞資訊1_, 新聞資訊2_ …).</param>
/// <param name="FoundPageIds">Pages the grounding search found: their persons are screened as SOURCE_SEARCH.</param>
public sealed record CaseInput(
    ScreenedSubject Subject,
    IReadOnlyList<CandidateRow> Rows,
    IReadOnlyDictionary<string, SourceProfile> Profiles,
    IReadOnlyDictionary<string, IReadOnlyList<NewsItem>> NewsByProfileId,
    IReadOnlyList<ImportedDecision> ImportedDecisions,
    IReadOnlyDictionary<string, string>? SourceHashes = null,
    IReadOnlyList<PageRecord>? Pages = null,
    ListSearchSnapshot? Retrieved = null,
    IReadOnlyList<PageId>? FoundPageIds = null,
    IReadOnlyList<RequestedPage>? RequestedPages = null);

public sealed record HitResult(
    [property: Description("名單（讀入時的結構化內容）")] SourceProfile Profile,
    [property: Description("疑似名單表中合併為此 hit 的列數；收到網頁的人物（WEB:）與只由名單搜尋找到的名單為 0")] int CandidateRows,
    [property: Description("名單條件")] IReadOnlyList<SourceCondition> Conditions,
    [property: Description("身分判斷與證據")] IdentityResult Identity,
    [property: Description("此組合的對外結果")] ScreeningAssessment PairResult,
    [property: Description("複核優先序")] ReviewPriority? ReviewPriority,
    [property: Description("對外結果的理由碼")] IReadOnlyList<string> PairReasonCodes,
    [property: Description("此組合待審核且傾向不符合（REVIEW_LEANS_NO_MATCH）：結果仍為 REVIEW，寫成不符合（待審核）")] bool LeansNoMatch,
    [property: Description("第 22 條建議，僅供參考")] DispositionRecommendation Disposition);

public sealed record CaseAnalysis(
    [property: Description("每筆名單一個 hit")] IReadOnlyList<HitResult> Hits,
    [property: Description("缺名單資料，或名單搜尋超過 100 筆上限，而無法評估的名單鍵；有任何一筆時 revision 不完整")] IReadOnlyList<ProfileKey> NotEvaluatedProfiles,
    [property: Description("自輸入檔讀入的舊決定")] IReadOnlyList<ImportedDecision> ImportedDecisions,
    [property: Description("分析所用的收到網頁：每頁每個人與受檢對象姓名的比對，候選人與非候選人都列出；沒有網頁時省略")] IReadOnlyList<PageScreening>? Pages = null,
    [property: Description("名單搜尋（searchList）找到的候選名單與途徑；案件未要求搜尋時省略")] IReadOnlyList<RetrievedProfile>? Retrieved = null,
    [property: Description("案件收到的網址（pageUrls）：每頁的編號、狀態與用途，依收到的順序；案件未給網址時省略")] IReadOnlyList<RequestedPage>? RequestedPages = null)
{
    [property: Description("儲存格式版本")]
    public int SchemaVersion { get; init; } = StoredFormat.Version;
}

public static class CaseAnalyzer
{
    /// <param name="asOf">The analysis never reads the machine's clock.</param>
    public static CaseAnalysis Analyze(CaseInput input, DateOnly asOf, IReadOnlyList<IStageReader>? stageReaders = null,
        NameFrequencyPolicy? nameFrequency = null, FellegiSunterParameters? matchWeight = null) =>
        Analyze(input, asOf, new NewsReadings(stageReaders, null), new IdentityRules(nameFrequency, matchWeight));

    /// <summary>From stage readings made elsewhere: no stage reader is asked.</summary>
    /// <param name="stageReadings">By Profile id; that each was read from that Profile's items is trusted, not checked.</param>
    /// <exception cref="ArgumentException">A Profile with attached news decides an ADVERSE_MEDIA condition and has no reading.</exception>
    public static CaseAnalysis Analyze(CaseInput input, DateOnly asOf, IReadOnlyDictionary<string, NewsStageReading> stageReadings,
        NameFrequencyPolicy? nameFrequency = null, FellegiSunterParameters? matchWeight = null) =>
        Analyze(input, asOf, new NewsReadings(null, stageReadings), new IdentityRules(nameFrequency, matchWeight));

    /// <summary>One request per list Profile id. A received page's persons are not asked: their stage is stored with the page.</summary>
    public static IReadOnlyList<NewsStageRequest> StageReadingRequests(CaseInput input) =>
        [.. ListHits(input).Hits.DistinctBy(h => h.ProfileId, StringComparer.Ordinal).Select(h => (h.ProfileId, Profile: input.Profiles[h.ProfileId], News: input.NewsByProfileId.GetValueOrDefault(h.ProfileId) ?? [], h.Rows))
            .Where(h => h.News.Count > 0 && SourceConditions.TakesNewsReading(h.Profile, IsRca(h.Rows), Flags(h.Rows)))
            .Select(h => new NewsStageRequest(h.ProfileId, [.. h.News.Select(n => n.Text)], h.Profile.Names, [.. h.News.Select(n => n.PublishedOn)]))];

    /// <remarks>
    /// Every pinned page and every person of it is asked, whether or not anyone resembled the customer, so which did is
    /// never sent (docs/domain/contexts-and-boundaries.md#list-data-that-leaves-with-a-case).
    /// </remarks>
    public static IReadOnlyList<NewsStageRequest> NewsReadingRequests(CaseInput input)
    {
        var staged = StageReadingRequests(input);
        var asked = staged.Select(r => r.ReadingKey).ToHashSet(StringComparer.Ordinal);
        var lists = ListHits(input).Hits.Select(h => input.Profiles[h.ProfileId]).Select(p => (Key: CaseNews.ReadingKey(p), News: CaseNews.Of(input, p), p.Names))
            .Where(x => x.News.Count > 0 && asked.Add(x.Key))
            .Select(x => new NewsStageRequest(x.Key, [.. x.News.Select(n => n.Text)], x.Names, [.. x.News.Select(n => n.PublishedOn)], DigestOnly: true)).ToList();
        var pages = (input.Pages ?? [])
            .SelectMany(page => (page.Persons ?? []).Select(person => (Person: person, News: PageCandidates.News(page, person), PageCandidates.Profile(person).Names)))
            // A person written only in masked forms is never a candidate.
            .Where(x => x.Names.Count > 0 && asked.Add(x.Person.ProfileKey.ToString()))
            .Select(x => new NewsStageRequest(x.Person.ProfileKey.ToString(), [x.News.Text], x.Names, [x.News.PublishedOn], DigestOnly: true));
        return [.. staged, .. lists, .. pages];
    }

    /// <summary>In hit order, without deciding anything.</summary>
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

    private static (List<(string ProfileId, IReadOnlyList<CandidateRow> Rows)> Hits, List<ProfileKey> NotEvaluated) ListHits(CaseInput input)
    {
        var rowsByProfile = input.Rows.GroupBy(r => r.ProfileId).ToList();
        var hits = rowsByProfile.Where(g => input.Profiles.ContainsKey(g.Key)).Select(g => (g.Key, (IReadOnlyList<CandidateRow>)[.. g])).ToList();
        var notEvaluated = rowsByProfile.Where(g => !input.Profiles.ContainsKey(g.Key)).Select(g => ProfileKey.Of(g.Key)).ToList();
        // A list search candidate without its Profile file, or past the limit, is not evaluated, never dropped.
        var inTable = rowsByProfile.Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        var searched = (input.Retrieved?.Candidates ?? []).Select((c, i) => (Candidate: c, At: i))
            .Where(x => !inTable.Contains(x.Candidate.ProfileId))
            .Select(x => (x.Candidate, Evaluated: x.At < ProfileIndex.MaxCandidates && input.Profiles.ContainsKey(x.Candidate.ProfileId))).ToList();
        hits.AddRange(searched.Where(x => x.Evaluated).Select(x => (x.Candidate.ProfileId, (IReadOnlyList<CandidateRow>)[])));
        notEvaluated.AddRange(searched.Where(x => !x.Evaluated).Select(x => x.Candidate.ProfileKey));
        return (hits, notEvaluated);
    }

    private static List<PageScreening>? Screen(CaseInput input) => input.Pages?.Select(p => PageCandidates.Screen(input.Subject, p,
        input.FoundPageIds?.Contains(p.PageId) == true ? RetrievalMode.SourceSearch : RetrievalMode.SourcePage)).ToList();

    private static IEnumerable<(PageRecord Page, PagePerson Person)> PageHits(CaseInput input, List<PageScreening>? pages) =>
        (input.Pages ?? []).Zip(pages ?? []).SelectMany(x => x.First.Persons!.Zip(x.Second.Persons).Where(p => p.Second.Candidate).Select(p => (x.First, p.First)));

    // One a page at most: the agreeing parties of a page are one candidate.
    private static IEnumerable<(PageRecord Page, SourceProfile Profile)> FirmHits(CaseInput input, List<PageScreening>? pages) =>
        (input.Pages ?? []).Zip(pages ?? []).SelectMany(x => (x.Second.Firms ?? []).Where(f => f.Candidate).Select(f => (x.First, PageCandidates.FirmProfile(x.Second.Firms!, f))));

    private static bool IsRca(IReadOnlyList<CandidateRow> rows) => rows.Any(r => r.IsRca);

    private static ListFlags Flags(IReadOnlyList<CandidateRow> rows) => ListFlags.Merge(rows.Select(r => r.Flags ?? ListFlags.None));

    private sealed record IdentityRules(NameFrequencyPolicy? NameFrequency, FellegiSunterParameters? MatchWeight);

    // Read here with these stage readers, or made elsewhere.
    private sealed record NewsReadings(IReadOnlyList<IStageReader>? StageReaders, IReadOnlyDictionary<string, NewsStageReading>? Made);

    private sealed record UndecidedHit(SourceProfile Profile, int Rows, IReadOnlyList<SourceCondition> Conditions, IReadOnlyList<NewsItem> News);

    /// <param name="rows">None for a Profile only the list search found (not RCA, no list flags).</param>
    private static HitResult Hit(CaseInput input, string profileId, IReadOnlyList<CandidateRow> rows, DateOnly today, NewsReadings stageReadings,
        IdentityRules rules)
    {
        var profile = input.Profiles[profileId];
        var news = input.NewsByProfileId.GetValueOrDefault(profileId) ?? [];
        var (isRca, flags) = (IsRca(rows), Flags(rows));
        var reading = stageReadings.Made?.GetValueOrDefault(profileId);
        var conditions = stageReadings.Made is null
            ? SourceConditions.DetermineWithNews(profile, isRca, [.. news.Select(n => n.Text)], today, flags, stageReadings.StageReaders)
            : SourceConditions.DetermineFromReading(profile, isRca, news.Count == 0 ? null : reading, today, flags);
        // A reading is used only by an ADVERSE_MEDIA condition: required there, and only there.
        if (stageReadings.Made is not null && news.Count > 0 && reading is null && conditions.Any(c => c.Type == ListType.AdverseMedia))
            throw new ArgumentException($"A stage reading is needed for the attached news of {profile.ProfileKey}, which has an ADVERSE_MEDIA condition.", nameof(stageReadings));
        return Pair(input.Subject, new(profile, rows.Count, conditions, news), today, rules);
    }

    // The stage comes from the pinned page, so the models are not asked again; the relevance facts are read here, as the
    // stored page person does not carry them.
    private static HitResult PageHit(CaseInput input, PageRecord page, PagePerson person, DateOnly today, IdentityRules rules)
    {
        var profile = PageCandidates.Profile(person);
        var news = PageCandidates.News(page, person);
        return Pair(input.Subject, new(profile, 0, SourceConditions.FromPage(person, profile, AmlRelevanceStated.Read(news.Text, profile.Names)), [news]), today, rules);
    }

    // The identity reads nothing from the page text: no stated age, birth date, gender or identifier is a firm's.
    private static HitResult FirmHit(CaseInput input, PageRecord page, SourceProfile profile, DateOnly today, IdentityRules rules) =>
        Pair(input.Subject, new(profile, 0, SourceConditions.FromPageJudgment(page.Judgment!), [PageCandidates.News(page, profile.ProfileKey)]), today, rules, readNews: false);

    /// <param name="readNews">False: the news is the hit's source only.</param>
    private static HitResult Pair(ScreenedSubject subject, UndecidedHit hit, DateOnly today, IdentityRules rules, bool readNews = true)
    {
        var (profile, rows, conditions, news) = hit;
        var identity = IdentityDecisionPolicy.Decide(subject, profile, readNews ? news : [], today, rules.NameFrequency, rules.MatchWeight);
        var pair = AssessmentPolicy.Assess(conditions, identity);
        var disposition = DispositionPolicy.Recommend(subject, profile, conditions, identity, news.Count > 0, today);
        return new HitResult(profile, rows, conditions, identity, pair.Result, pair.Priority, pair.ReasonCodes, pair.LeansNoMatch, disposition);
    }
}
