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
public sealed record CaseInput(
    ScreenedSubject Subject,
    IReadOnlyList<CandidateRow> Rows,
    IReadOnlyDictionary<string, SourceProfile> Profiles,
    IReadOnlyDictionary<string, IReadOnlyList<NewsItem>> NewsByProfileId,
    IReadOnlyList<ImportedDecision> ImportedDecisions,
    IReadOnlyDictionary<string, string>? SourceHashes = null,
    IReadOnlyList<PageRecord>? Pages = null,
    ListSearchSnapshot? Retrieved = null);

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
    [property: Description("名單搜尋（searchList）找到的候選名單與途徑；案件未要求搜尋時省略")] IReadOnlyList<RetrievedProfile>? Retrieved = null)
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
        NameFrequencyPolicy? nameFrequency = null, FellegiSunterParameters? matchWeight = null)
    {
        var today = asOf;
        var rules = new IdentityRules(nameFrequency, matchWeight);
        var rowsByProfile = input.Rows.GroupBy(r => r.ProfileId).ToList();
        var hits = rowsByProfile.Where(g => input.Profiles.ContainsKey(g.Key)).Select(g => Hit(input, g.Key, [.. g], today, stageReaders, rules)).ToList();
        var notEvaluated = rowsByProfile.Where(g => !input.Profiles.ContainsKey(g.Key)).Select(g => ProfileKeys.KeyOf(g.Key)).ToList();
        // The list search's candidates (INDEX_SEARCH): one in the table is that table hit; any other is a hit of its own, up to
        // the limit; one without its Profile file, or past the limit, is not evaluated, never dropped.
        var inTable = rowsByProfile.Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        var retrieved = input.Retrieved?.Candidates;
        foreach (var (candidate, at) in (retrieved ?? []).Select((c, i) => (c, i)).Where(x => !inTable.Contains(x.c.ProfileId)))
        {
            if (at < ListSearch.MaxCandidates && input.Profiles.ContainsKey(candidate.ProfileId))
                hits.Add(Hit(input, candidate.ProfileId, [], today, stageReaders, rules));
            else notEvaluated.Add(candidate.ProfileKey);
        }
        // A received page's persons, screened by name (SOURCE_PAGE): each candidate is a hit, read from the pinned page.
        var pages = input.Pages?.Select(p => PageCandidates.Screen(input.Subject, p)).ToList();
        foreach (var (page, screened) in (input.Pages ?? []).Zip(pages ?? []))
            hits.AddRange(page.Persons!.Zip(screened.Persons).Where(x => x.Second.Candidate).Select(x => PageHit(input, page, x.First, today, rules)));
        return new CaseAnalysis(hits, notEvaluated, input.ImportedDecisions, pages, retrieved);
    }

    // The configured numbers the identity decision reads, passed together.
    private sealed record IdentityRules(NameFrequencyPolicy? NameFrequency, FellegiSunterParameters? MatchWeight);

    /// <param name="rows">The Profile's candidate table rows; none for a Profile only the list search found (not RCA, no list flags).</param>
    private static HitResult Hit(CaseInput input, string profileId, IReadOnlyList<CandidateRow> rows, DateOnly today, IReadOnlyList<IStageReader>? stageReaders,
        IdentityRules rules)
    {
        var profile = input.Profiles[profileId];
        var news = input.NewsByProfileId.GetValueOrDefault(profileId) ?? [];
        var conditions = SourceConditions.DetermineWithNews(profile, rows.Any(r => r.IsRca), [.. news.Select(n => n.Text)],
            ListFlags.Merge(rows.Select(r => r.Flags ?? ListFlags.None)), today, stageReaders);
        return Pair(input.Subject, profile, rows.Count, conditions, news, today, rules);
    }

    // The stage was read and voted when the page was read; it is taken from the pinned page, so the models are not asked again.
    private static HitResult PageHit(CaseInput input, PageRecord page, PagePerson person, DateOnly today, IdentityRules rules)
    {
        var profile = PageCandidates.Profile(person);
        return Pair(input.Subject, profile, 0, SourceConditions.FromPage(person, profile, page.Text!), [PageCandidates.News(page, person)], today, rules);
    }

    private static HitResult Pair(ScreenedSubject subject, SourceProfile profile, int rows, IReadOnlyList<SourceCondition> conditions, IReadOnlyList<NewsItem> news,
        DateOnly today, IdentityRules rules)
    {
        var identity = IdentityDecisionPolicy.Decide(subject, profile, news, today, rules.NameFrequency, rules.MatchWeight);
        var pair = AssessmentPolicy.Assess(conditions, identity);
        var disposition = DispositionPolicy.Recommend(subject, profile, conditions, identity, news.Count > 0, today);
        return new HitResult(profile, rows, conditions, identity, pair.Result, pair.Priority, pair.ReasonCodes, disposition);
    }
}
