using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases;

public static class CaseAnalyzer
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "The Case, the day, the stage readings and the rules")]
    public static CaseAnalysis Analyze(CaseInput input, DateOnly asOf, IReadOnlyDictionary<string, NewsStageReading> stageReadings, IdentityRules rules)
    {
        var (listed, notEvaluated) = ListAlerts(input);
        var documents = Screen(input);
        ScreenedPair Pair(SourceProfile profile, params IReadOnlyList<NewsItem> news) => new(input.Subject, profile, news, asOf);
        NewsStageReading Read(DocumentPerson person, string text) => stageReadings.GetValueOrDefault(person.ProfileKey.ToString()) ?? person.ReadByTheRules(text);
        List<RaisedAlert> raised =
        [
            .. listed.Select(a => new RaisedAlert(Pair(a.Listed.Profile, a.News), a.Conditions(stageReadings, asOf), a.Rows)),
            .. DocumentAlerts(input, documents).Select(x => new RaisedAlert(Pair(x.Profile, x.News), SourceConditions.FromDocument(x.Person, x.Profile, Read(x.Person, x.News.Text)))),
            .. FirmAlerts(input, documents).Select(x => new RaisedAlert(Pair(x.Profile), SourceConditions.FromPageAssessment(x.Record.PageAssessment!))),
        ];
        return new CaseAnalysis(raised.ConvertAll(alert => alert.Decide(rules)), notEvaluated, input.ImportedDecisions, documents, input.Retrieved?.Candidates, input.DocumentOutcomes(), input.UnreadCandidateRows,
            input.JudgmentLookup, input.LatestSearch);
    }

    public static IReadOnlyList<NewsStageRequest> StageReadingRequests(CaseInput input) => [.. ListStageRequests(input), .. DocumentRequests(input).Where(r => !r.DigestOnly)];

    private static IReadOnlyList<NewsStageRequest> ListStageRequests(CaseInput input) =>
        [.. ListAlerts(input).Alerts.DistinctBy(alert => alert.ProfileId).Where(alert => alert.News.Count > 0 && SourceConditions.TakesNewsReading(alert.Listed))
            .Select(alert => Request(alert.ProfileId.Value, alert.News, alert.Listed.Profile.Names))];

    private static NewsStageRequest Request(string key, IReadOnlyList<NewsItem> news, IReadOnlyList<string> names) =>
        new(key, [.. news.Select(n => n.Text)], names, [.. news.Select(n => n.PublishedOn)], Pages: [.. news.Select(n => n.Page)]);

    public static IReadOnlyList<NewsStageRequest> NewsReadingRequests(CaseInput input)
    {
        var staged = ListStageRequests(input);
        var asked = staged.Select(r => r.ReadingKey).ToHashSet(StringComparer.Ordinal);
        var lists = ListAlerts(input).Alerts.Select(alert => alert.Listed.Profile)
            .SelectMany(p => new[] { (Key: CaseNews.ReadingKey(p), News: input.EvidenceNewsOf(p.ProfileKey), p.Names), (Key: CaseNews.NotNamingKey(p), News: input.NewsNotNaming(p.ProfileKey), p.Names) })
            .Where(x => x.News.Count > 0 && asked.Add(x.Key))
            .Select(x => Request(x.Key, x.News, x.Names) with { DigestOnly = true }).ToList();
        return [.. staged, .. lists, .. DocumentRequests(input)];
    }

    private static IEnumerable<NewsStageRequest> DocumentRequests(CaseInput input) =>
        (input.ScreenedDocuments() ?? []).DistinctBy(document => document.DocumentId)
            .SelectMany(document => (document.Persons ?? []).Select(person => (Document: document, Person: person, News: DocumentCandidates.News(document), DocumentCandidates.Profile(person).Names)))
            .Where(x => x.Names.Count > 0)
            .Select(x => Request(x.Person.ProfileKey.ToString(), [x.News], x.Names) with { DigestOnly = x.Document.JudgmentId is not null });

    public static IReadOnlyList<SourceProfile> AlertProfiles(CaseInput input)
    {
        var documents = Screen(input);
        return [.. ListAlerts(input).Alerts.Select(alert => alert.Listed.Profile), .. DocumentAlerts(input, documents).Select(x => x.Profile),
            .. FirmAlerts(input, documents).Select(x => x.Profile)];
    }

    private static (List<ListedAlert> Alerts, List<ProfileKey> NotEvaluated) ListAlerts(CaseInput input)
    {
        var rowsByProfile = input.Rows.GroupBy(r => r.ProfileId).ToList();
        var alerts = rowsByProfile.Where(g => input.Profiles.ContainsKey(g.Key)).Select(g => ListedAlert.Of(input, g.Key, g.Count())).ToList();
        var notEvaluated = rowsByProfile.Where(g => !input.Profiles.ContainsKey(g.Key)).Select(g => ProfileKey.Of(g.Key)).ToList();
        var inTable = rowsByProfile.Select(g => g.Key).ToHashSet();
        var searched = (input.Retrieved?.Candidates ?? []).Select((c, i) => (Candidate: c, At: i))
            .Where(x => !inTable.Contains(x.Candidate.ProfileId))
            .Select(x => (x.Candidate, Evaluated: x.At < ProfileIndex.MaxCandidates && input.Profiles.ContainsKey(x.Candidate.ProfileId))).ToList();
        alerts.AddRange(searched.Where(x => x.Evaluated).Select(x => ListedAlert.Of(input, x.Candidate.ProfileId, 0)));
        notEvaluated.AddRange(searched.Where(x => !x.Evaluated).Select(x => x.Candidate.ProfileKey));
        return (alerts, notEvaluated);
    }

    private static List<DocumentScreening>? Screen(CaseInput input) =>
        input.ScreenedDocuments()?.Select(p => DocumentCandidates.Screen(input.Subject, p, input.RetrievalOf(p))).ToList();

    private static IEnumerable<(DocumentPerson Person, SourceProfile Profile, NewsItem News)> DocumentAlerts(CaseInput input, List<DocumentScreening>? documents) =>
        (input.ScreenedDocuments() ?? []).Zip(documents ?? []).SelectMany(x => x.First.Persons!.Zip(x.Second.Persons).Where(p => p.Second.Candidate)
            .Select(p => (p.First, DocumentCandidates.Profile(p.First), DocumentCandidates.News(x.First))));

    private static IEnumerable<(DocumentRecord Record, SourceProfile Profile)> FirmAlerts(CaseInput input, List<DocumentScreening>? documents) =>
        (input.ScreenedDocuments() ?? []).Zip(documents ?? []).SelectMany(x => (x.Second.Firms ?? []).Where(f => f.Candidate).Select(f => (x.First, DocumentCandidates.FirmProfile(x.Second.Firms!, f))));

    private sealed record ListedAlert(ProfileId ProfileId, ListedProfile Listed, int Rows, IReadOnlyList<NewsItem> News)
    {
        public static ListedAlert Of(CaseInput input, ProfileId profileId, int rows) =>
            new(profileId, input.Listed(profileId), rows, input.EvidenceNewsOf(ProfileKey.Of(profileId)));

        public IReadOnlyList<SourceCondition> Conditions(IReadOnlyDictionary<string, NewsStageReading> stageReadings, DateOnly today)
        {
            var reading = stageReadings.GetValueOrDefault(ProfileId.Value);
            var conditions = SourceConditions.Determine(Listed, News.Count == 0 ? null : reading, today);
            if (News.Count > 0 && reading is null && conditions.Any(c => c.Type == ListType.AdverseMedia))
                throw new ArgumentException($"A stage reading is needed for the attached news of {Listed.Profile.ProfileKey}, which has an ADVERSE_MEDIA condition.", nameof(stageReadings));
            return conditions;
        }
    }
}
