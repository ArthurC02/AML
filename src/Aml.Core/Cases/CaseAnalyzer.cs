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

public sealed record AlertResult(
    [property: Description("名單（讀入時的結構化內容）")] SourceProfile Profile,
    [property: Description("疑似名單表中合併為此警示的列數；網頁（WEB:）與裁判書（JY:）的人物、只由名單搜尋找到的名單為 0")] int CandidateRows,
    [property: Description("名單條件")] IReadOnlyList<SourceCondition> Conditions,
    [property: Description("身分判斷與證據")] IdentityResult Identity,
    [property: Description("此組合的對外結果")] ScreeningAssessment PairResult,
    [property: Description("複核優先序")] ReviewPriority? ReviewPriority,
    [property: Description("對外結果的理由碼")] IReadOnlyList<string> PairReasonCodes,
    [property: Description("待審核組合的傾向（只在 REVIEW 旁）：TOWARD_NO_MATCH 寫成不符合（待審核）、TOWARD_MATCH 寫成符合（待審核），結果仍為 REVIEW；其餘為 NONE")] Leaning Leaning,
    [property: Description("第 22 條建議，僅供參考")] DispositionRecommendation Disposition);

public static class CaseAnalyzer
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "The Case, the day, the stage readings and the rules")]
    public static CaseAnalysis Analyze(CaseInput input, DateOnly asOf, IReadOnlyDictionary<string, NewsStageReading> stageReadings, IdentityRules? rules = null)
    {
        var (listed, notEvaluated) = ListAlerts(input);
        var documents = Screen(input);
        List<UndecidedAlert> undecided =
        [
            .. listed.Select(h => h.Undecided(input.Subject, stageReadings, asOf)),
            .. DocumentAlerts(input, documents).Select(x => DocumentAlert(input.Subject, x.Record, x.Person)),
            .. FirmAlerts(input, documents).Select(x => FirmAlert(input.Subject, x.Record, x.Profile)),
        ];
        var alerts = undecided.Select(h => h.Decided(IdentityDecisionPolicy.Decide(new(input.Subject, h.Pair.Profile, h.News, asOf), rules), asOf)).ToList();
        return new CaseAnalysis(alerts, notEvaluated, input.ImportedDecisions, documents, input.Retrieved?.Candidates, input.RequestedDocuments, input.UnreadCandidateRows,
            input.JudgmentLookup, input.LatestSearch);
    }

    public static IReadOnlyList<NewsStageRequest> StageReadingRequests(CaseInput input) =>
        [.. ListAlerts(input).Alerts.DistinctBy(h => h.ProfileId).Where(h => h.News.Count > 0 && SourceConditions.TakesNewsReading(h.Listed))
            .Select(h => new NewsStageRequest(h.ProfileId.Value, [.. h.News.Select(n => n.Text)], h.Listed.Profile.Names, [.. h.News.Select(n => n.PublishedOn)]))];

    public static IReadOnlyList<NewsStageRequest> NewsReadingRequests(CaseInput input)
    {
        var staged = StageReadingRequests(input);
        var asked = staged.Select(r => r.ReadingKey).ToHashSet(StringComparer.Ordinal);
        var lists = ListAlerts(input).Alerts.Select(h => h.Listed.Profile).Select(p => (Key: CaseNews.ReadingKey(p), News: CaseNews.Of(input, p), p.Names))
            .Where(x => x.News.Count > 0 && asked.Add(x.Key))
            .Select(x => new NewsStageRequest(x.Key, [.. x.News.Select(n => n.Text)], x.Names, [.. x.News.Select(n => n.PublishedOn)], DigestOnly: true)).ToList();
        var documents = (input.Documents ?? [])
            .SelectMany(document => (document.Persons ?? []).Select(person => (Person: person, News: DocumentCandidates.News(document, person), DocumentCandidates.Profile(person).Names)))
            .Where(x => x.Names.Count > 0 && asked.Add(x.Person.ProfileKey.ToString()))
            .Select(x => new NewsStageRequest(x.Person.ProfileKey.ToString(), [x.News.Text], x.Names, [x.News.PublishedOn], DigestOnly: true));
        return [.. staged, .. lists, .. documents];
    }

    public static IReadOnlyList<SourceProfile> AlertProfiles(CaseInput input) =>
        [.. ListAlerts(input).Alerts.Select(h => h.Listed.Profile), .. DocumentAlerts(input, Screen(input)).Select(x => DocumentCandidates.Profile(x.Person)),
            .. FirmAlerts(input, Screen(input)).Select(x => x.Profile)];

    private static (List<ListedAlert> Alerts, List<ProfileKey> NotEvaluated) ListAlerts(CaseInput input)
    {
        var rowsByProfile = input.Rows.GroupBy(r => r.ProfileId).ToList();
        var alerts = rowsByProfile.Where(g => input.Profiles.ContainsKey(g.Key)).Select(g => ListedAlert.Of(input, g.Key, [.. g])).ToList();
        var notEvaluated = rowsByProfile.Where(g => !input.Profiles.ContainsKey(g.Key)).Select(g => ProfileKey.Of(g.Key)).ToList();
        var inTable = rowsByProfile.Select(g => g.Key).ToHashSet();
        var searched = (input.Retrieved?.Candidates ?? []).Select((c, i) => (Candidate: c, At: i))
            .Where(x => !inTable.Contains(x.Candidate.ProfileId))
            .Select(x => (x.Candidate, Evaluated: x.At < ProfileIndex.MaxCandidates && input.Profiles.ContainsKey(x.Candidate.ProfileId))).ToList();
        alerts.AddRange(searched.Where(x => x.Evaluated).Select(x => ListedAlert.Of(input, x.Candidate.ProfileId, [])));
        notEvaluated.AddRange(searched.Where(x => !x.Evaluated).Select(x => x.Candidate.ProfileKey));
        return (alerts, notEvaluated);
    }

    private static List<DocumentScreening>? Screen(CaseInput input) =>
        input.Documents?.Select(p => DocumentCandidates.Screen(input.Subject, p, SourceOf(p, input.FoundPageIds))).ToList();

    private static RetrievalMode SourceOf(DocumentRecord document, IReadOnlyList<DocumentId>? foundPageIds)
    {
        if (document.JudgmentId is not null) return RetrievalMode.SourceJudgment;
        return foundPageIds?.Contains(document.DocumentId) == true ? RetrievalMode.SourceSearch : RetrievalMode.SourcePage;
    }

    private static IEnumerable<(DocumentRecord Record, DocumentPerson Person)> DocumentAlerts(CaseInput input, List<DocumentScreening>? documents) =>
        (input.Documents ?? []).Zip(documents ?? []).SelectMany(x => x.First.Persons!.Zip(x.Second.Persons).Where(p => p.Second.Candidate).Select(p => (x.First, p.First)));

    private static IEnumerable<(DocumentRecord Record, SourceProfile Profile)> FirmAlerts(CaseInput input, List<DocumentScreening>? documents) =>
        (input.Documents ?? []).Zip(documents ?? []).SelectMany(x => (x.Second.Firms ?? []).Where(f => f.Candidate).Select(f => (x.First, DocumentCandidates.FirmProfile(x.Second.Firms!, f))));

    private sealed record ListedAlert(ProfileId ProfileId, ListedProfile Listed, int Rows, IReadOnlyList<NewsItem> News)
    {
        public static ListedAlert Of(CaseInput input, ProfileId profileId, IReadOnlyList<CandidateRow> rows) =>
            new(profileId, new(input.Profiles[profileId], rows.Any(r => r.IsRca), ListFlags.Merge(rows.Select(r => r.Flags ?? ListFlags.None))), rows.Count,
                input.NewsByProfileId.GetValueOrDefault(profileId) ?? []);

        public UndecidedAlert Undecided(ScreenedSubject subject, IReadOnlyDictionary<string, NewsStageReading> stageReadings, DateOnly today)
        {
            var reading = stageReadings.GetValueOrDefault(ProfileId.Value);
            var conditions = SourceConditions.Determine(Listed, News.Count == 0 ? null : reading, today);
            if (News.Count > 0 && reading is null && conditions.Any(c => c.Type == ListType.AdverseMedia))
                throw new ArgumentException($"A stage reading is needed for the attached news of {Listed.Profile.ProfileKey}, which has an ADVERSE_MEDIA condition.", nameof(stageReadings));
            return new(new(subject, Listed.Profile, conditions, News.Count > 0), Rows, News);
        }
    }

    private sealed record UndecidedAlert(PairWithConditions Pair, int Rows, IReadOnlyList<NewsItem> News)
    {
        public AlertResult Decided(IdentityResult identity, DateOnly today)
        {
            var pair = AssessmentPolicy.Assess(Pair.Conditions, identity);
            return new(Pair.Profile, Rows, Pair.Conditions, identity, pair.Result, pair.Priority, pair.ReasonCodes, pair.Leaning, DispositionPolicy.Recommend(Pair, identity, today));
        }
    }

    private static UndecidedAlert DocumentAlert(ScreenedSubject subject, DocumentRecord document, DocumentPerson person)
    {
        var profile = DocumentCandidates.Profile(person);
        var news = DocumentCandidates.News(document, person);
        var conditions = SourceConditions.FromDocument(person, profile, AmlRelevanceStated.Read(news.Text, profile.Names));
        return new(new(subject, profile, conditions, HasNews: true), 0, [news]);
    }

    private static UndecidedAlert FirmAlert(ScreenedSubject subject, DocumentRecord document, SourceProfile profile) =>
        new(new(subject, profile, SourceConditions.FromPageJudgment(document.PageJudgment!), HasNews: true), 0, []);
}
