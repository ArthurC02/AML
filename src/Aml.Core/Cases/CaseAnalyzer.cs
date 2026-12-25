using System.ComponentModel;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases;

public sealed record CaseInput(
    ScreenedSubject Subject,
    IReadOnlyList<CandidateRow> Rows,
    IReadOnlyDictionary<ProfileId, SourceProfile> Profiles,
    IReadOnlyDictionary<ProfileId, IReadOnlyList<NewsItem>> NewsByProfileId,
    IReadOnlyList<ImportedDecision> ImportedDecisions,
    IReadOnlyDictionary<string, string>? SourceHashes = null,
    IReadOnlyList<DocumentRecord>? Documents = null,
    ListSearchSnapshot? Retrieved = null,
    IReadOnlyList<DocumentId>? FoundPageIds = null,
    IReadOnlyList<RequestedDocument>? RequestedDocuments = null,
    IReadOnlyList<int>? UnreadCandidateRows = null,
    JudgmentLookup? JudgmentLookup = null,
    LatestSearch? LatestSearch = null);

public sealed record HitResult(
    [property: Description("名單（讀入時的結構化內容）")] SourceProfile Profile,
    [property: Description("疑似名單表中合併為此 hit 的列數；網頁（WEB:）與裁判書（JY:）的人物、只由名單搜尋找到的名單為 0")] int CandidateRows,
    [property: Description("名單條件")] IReadOnlyList<SourceCondition> Conditions,
    [property: Description("身分判斷與證據")] IdentityResult Identity,
    [property: Description("此組合的對外結果")] ScreeningAssessment PairResult,
    [property: Description("複核優先序")] ReviewPriority? ReviewPriority,
    [property: Description("對外結果的理由碼")] IReadOnlyList<string> PairReasonCodes,
    [property: Description("待審核組合的傾向（只在 REVIEW 旁）：TOWARD_NO_MATCH 寫成不符合（待審核）、TOWARD_MATCH 寫成符合（待審核），結果仍為 REVIEW；其餘為 NONE")] Leaning Leaning,
    [property: Description("第 22 條建議，僅供參考")] DispositionRecommendation Disposition);

public sealed record CaseAnalysis(
    [property: Description("每筆名單一個 hit")] IReadOnlyList<HitResult> Hits,
    [property: Description("缺名單資料，或名單搜尋超過 100 筆上限，而無法評估的名單鍵；有任何一筆時 revision 不完整")] IReadOnlyList<ProfileKey> NotEvaluatedProfiles,
    [property: Description("自輸入檔讀入的舊決定")] IReadOnlyList<ImportedDecision> ImportedDecisions,
    [property: Description("分析所用的網頁與裁判書：每份文件每個人與受檢對象姓名的比對，候選人與非候選人都列出；都沒有時省略")] IReadOnlyList<DocumentScreening>? Documents = null,
    [property: Description("名單搜尋（searchList）找到的候選名單與途徑；案件未要求搜尋時省略")] IReadOnlyList<RetrievedProfile>? Retrieved = null,
    [property: Description("案件收到的網址（pageUrls）：每頁的編號、狀態與用途，依收到的順序；案件未給網址時省略")] IReadOnlyList<RequestedDocument>? RequestedDocuments = null,
    [property: Description("疑似名單表中無法讀取的列（格數不足或編號不是數字）在案件資訊的行號，從 1 起算；有任何一列時 revision 不完整，沒有時省略")] IReadOnlyList<int>? UnreadCandidateRows = null,
    [property: Description("案件最近一次裁判書查詢的結果：是否完整、缺漏原因、收集範圍、未比對的人數與裁判書；案件未查詢裁判書時省略")] JudgmentLookup? JudgmentLookup = null,
    [property: Description("案件最近一次寫入 revision 的網頁搜尋與其未讀取的網頁數；沒有時省略")] LatestSearch? LatestSearch = null)
{
    [property: Description("儲存格式版本")]
    public int SchemaVersion { get; init; } = StoredFormat.Version;
}

public static class CaseAnalyzer
{
    public static CaseAnalysis Analyze(CaseInput input, DateOnly asOf, IReadOnlyDictionary<string, NewsStageReading> stageReadings, IdentityRules? rules = null)
    {
        rules ??= IdentityRules.Default;
        var (listed, notEvaluated) = ListHits(input);
        var hits = listed.Select(h => Hit(input, h.ProfileId, h.Rows, asOf, stageReadings, rules)).ToList();
        var documents = Screen(input);
        hits.AddRange(DocumentHits(input, documents).Select(x => DocumentHit(input, x.Record, x.Person, asOf, rules)));
        hits.AddRange(FirmHits(input, documents).Select(x => FirmHit(input, x.Record, x.Profile, asOf, rules)));
        return new CaseAnalysis(hits, notEvaluated, input.ImportedDecisions, documents, input.Retrieved?.Candidates, input.RequestedDocuments, input.UnreadCandidateRows,
            input.JudgmentLookup, input.LatestSearch);
    }

    public static IReadOnlyList<NewsStageRequest> StageReadingRequests(CaseInput input) =>
        [.. ListHits(input).Hits.DistinctBy(h => h.ProfileId).Select(h => (h.ProfileId, Profile: input.Profiles[h.ProfileId], News: input.NewsByProfileId.GetValueOrDefault(h.ProfileId) ?? [], h.Rows))
            .Where(h => h.News.Count > 0 && SourceConditions.TakesNewsReading(h.Profile, IsRca(h.Rows), Flags(h.Rows)))
            .Select(h => new NewsStageRequest(h.ProfileId.Value, [.. h.News.Select(n => n.Text)], h.Profile.Names, [.. h.News.Select(n => n.PublishedOn)]))];

    public static IReadOnlyList<NewsStageRequest> NewsReadingRequests(CaseInput input)
    {
        var staged = StageReadingRequests(input);
        var asked = staged.Select(r => r.ReadingKey).ToHashSet(StringComparer.Ordinal);
        var lists = ListHits(input).Hits.Select(h => input.Profiles[h.ProfileId]).Select(p => (Key: CaseNews.ReadingKey(p), News: CaseNews.Of(input, p), p.Names))
            .Where(x => x.News.Count > 0 && asked.Add(x.Key))
            .Select(x => new NewsStageRequest(x.Key, [.. x.News.Select(n => n.Text)], x.Names, [.. x.News.Select(n => n.PublishedOn)], DigestOnly: true)).ToList();
        var documents = (input.Documents ?? [])
            .SelectMany(document => (document.Persons ?? []).Select(person => (Person: person, News: DocumentCandidates.News(document, person), DocumentCandidates.Profile(person).Names)))
            .Where(x => x.Names.Count > 0 && asked.Add(x.Person.ProfileKey.ToString()))
            .Select(x => new NewsStageRequest(x.Person.ProfileKey.ToString(), [x.News.Text], x.Names, [x.News.PublishedOn], DigestOnly: true));
        return [.. staged, .. lists, .. documents];
    }

    public static IReadOnlyList<SourceProfile> HitProfiles(CaseInput input) =>
        [.. ListHits(input).Hits.Select(h => input.Profiles[h.ProfileId]), .. DocumentHits(input, Screen(input)).Select(x => DocumentCandidates.Profile(x.Person)),
            .. FirmHits(input, Screen(input)).Select(x => x.Profile)];

    private static (List<(ProfileId ProfileId, IReadOnlyList<CandidateRow> Rows)> Hits, List<ProfileKey> NotEvaluated) ListHits(CaseInput input)
    {
        var rowsByProfile = input.Rows.GroupBy(r => r.ProfileId).ToList();
        var hits = rowsByProfile.Where(g => input.Profiles.ContainsKey(g.Key)).Select(g => (g.Key, (IReadOnlyList<CandidateRow>)[.. g])).ToList();
        var notEvaluated = rowsByProfile.Where(g => !input.Profiles.ContainsKey(g.Key)).Select(g => ProfileKey.Of(g.Key)).ToList();
        var inTable = rowsByProfile.Select(g => g.Key).ToHashSet();
        var searched = (input.Retrieved?.Candidates ?? []).Select((c, i) => (Candidate: c, At: i))
            .Where(x => !inTable.Contains(x.Candidate.ProfileId))
            .Select(x => (x.Candidate, Evaluated: x.At < ProfileIndex.MaxCandidates && input.Profiles.ContainsKey(x.Candidate.ProfileId))).ToList();
        hits.AddRange(searched.Where(x => x.Evaluated).Select(x => (x.Candidate.ProfileId, (IReadOnlyList<CandidateRow>)[])));
        notEvaluated.AddRange(searched.Where(x => !x.Evaluated).Select(x => x.Candidate.ProfileKey));
        return (hits, notEvaluated);
    }

    private static List<DocumentScreening>? Screen(CaseInput input) => input.Documents?.Select(p => DocumentCandidates.Screen(input.Subject, p,
        p.JudgmentId is not null ? RetrievalMode.SourceJudgment
        : input.FoundPageIds?.Contains(p.DocumentId) == true ? RetrievalMode.SourceSearch : RetrievalMode.SourcePage)).ToList();

    private static IEnumerable<(DocumentRecord Record, DocumentPerson Person)> DocumentHits(CaseInput input, List<DocumentScreening>? documents) =>
        (input.Documents ?? []).Zip(documents ?? []).SelectMany(x => x.First.Persons!.Zip(x.Second.Persons).Where(p => p.Second.Candidate).Select(p => (x.First, p.First)));

    private static IEnumerable<(DocumentRecord Record, SourceProfile Profile)> FirmHits(CaseInput input, List<DocumentScreening>? documents) =>
        (input.Documents ?? []).Zip(documents ?? []).SelectMany(x => (x.Second.Firms ?? []).Where(f => f.Candidate).Select(f => (x.First, DocumentCandidates.FirmProfile(x.Second.Firms!, f))));

    private static bool IsRca(IReadOnlyList<CandidateRow> rows) => rows.Any(r => r.IsRca);

    private static ListFlags Flags(IReadOnlyList<CandidateRow> rows) => ListFlags.Merge(rows.Select(r => r.Flags ?? ListFlags.None));

    private sealed record UndecidedHit(SourceProfile Profile, int Rows, IReadOnlyList<SourceCondition> Conditions, IReadOnlyList<NewsItem> News);

    private static HitResult Hit(CaseInput input, ProfileId profileId, IReadOnlyList<CandidateRow> rows, DateOnly today,
        IReadOnlyDictionary<string, NewsStageReading> stageReadings, IdentityRules rules)
    {
        var profile = input.Profiles[profileId];
        var news = input.NewsByProfileId.GetValueOrDefault(profileId) ?? [];
        var (isRca, flags) = (IsRca(rows), Flags(rows));
        var reading = stageReadings.GetValueOrDefault(profileId.Value);
        var conditions = SourceConditions.Determine(profile, isRca, news.Count == 0 ? null : reading, today, flags);
        if (news.Count > 0 && reading is null && conditions.Any(c => c.Type == ListType.AdverseMedia))
            throw new ArgumentException($"A stage reading is needed for the attached news of {profile.ProfileKey}, which has an ADVERSE_MEDIA condition.", nameof(stageReadings));
        return Pair(input.Subject, new(profile, rows.Count, conditions, news), today, rules);
    }

    private static HitResult DocumentHit(CaseInput input, DocumentRecord document, DocumentPerson person, DateOnly today, IdentityRules rules)
    {
        var profile = DocumentCandidates.Profile(person);
        var news = DocumentCandidates.News(document, person);
        return Pair(input.Subject, new(profile, 0, SourceConditions.FromDocument(person, profile, AmlRelevanceStated.Read(news.Text, profile.Names)), [news]), today, rules);
    }

    private static HitResult FirmHit(CaseInput input, DocumentRecord document, SourceProfile profile, DateOnly today, IdentityRules rules) =>
        Pair(input.Subject, new(profile, 0, SourceConditions.FromPageJudgment(document.PageJudgment!), [DocumentCandidates.News(document, profile.ProfileKey)]), today, rules, readNews: false);

    private static HitResult Pair(ScreenedSubject subject, UndecidedHit hit, DateOnly today, IdentityRules rules, bool readNews = true)
    {
        var (profile, rows, conditions, news) = hit;
        var identity = IdentityDecisionPolicy.Decide(subject, profile, readNews ? news : [], today, rules);
        var pair = AssessmentPolicy.Assess(conditions, identity);
        var disposition = DispositionPolicy.Recommend(subject, profile, conditions, identity, news.Count > 0, today);
        return new HitResult(profile, rows, conditions, identity, pair.Result, pair.Priority, pair.ReasonCodes, pair.Leaning, disposition);
    }
}
