using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases.Explanation;

public sealed record AnalysedCase(CaseInput Input, CaseAnalysis Analysis, DateOnly? AsOf, IdentityRules Rules);

public static partial class ExplanationBuilder
{
    public static CaseExplanation Build(AnalysedCase analysed, IReadOnlyList<IReadOnlyList<NewsDigest>>? digests = null)
    {
        var (input, analysis, asOf, _) = analysed;
        digests ??= CaseNews.Digests(CaseNews.OfAlerts(input, analysis.Alerts.Select(h => h.Profile)), null, asOf);
        if (digests.Count != analysis.Alerts.Count)
            throw new ArgumentException("Expected one digest list per alert.", nameof(digests));

        var rowsByProfile = input.Rows.ToLookup(r => ProfileKey.Of(r.ProfileId));
        return new(analysis.CaseResult(),
            analysis.Alerts.Select(h => Compared(h, analysed))
                .Select((c, i) => WithDigests(Alert(i + 1, c, [.. rowsByProfile[c.Alert.Profile.ProfileKey]]), digests[i], c.News.Count)).ToList(),
            analysis.NotEvaluatedProfiles,
            input.ImportedDecisions,
            null,
            RequestedDocuments.NotRead(analysis.RequestedDocuments) is > 0 and var notRead ? notRead : null,
            JudgmentLookupWords.Said(analysis.JudgmentLookup),
            SearchWords.Said(analysis.LatestSearch));
    }

    private static AlertExplanation Alert(int number, ComparedAlert c, List<CandidateRow> candidateRows)
    {
        var (h, identity) = (c.Alert, c.Alert.Identity);
        var p = h.Profile;
        var subject = c.Case.Input.Subject;
        return new AlertExplanation(number, c.SubjectLabel, p.ProfileKey.Id, p.ProfileKey, p.Names.Count > 0 ? p.Names[0] : null,
            MatchedNames: candidateRows.Select(r => r.MatchedName).Distinct().ToList(), IsRca: candidateRows.Any(r => r.IsRca),
            SourceCategories: c.Categories, SourceConditions: h.Conditions, AttachedNews: c.News.Count > 0, Comparison: c.Rows, RelatedParties: RelatedParties(subject, p),
            Support: c.Support, Conflicts: identity.Evidence.Values.Where(v => v.Status == ComparisonStatus.Conflict).ToList(), UnknownFields: c.Unknown,
            HardConflict: identity.HardConflict, Stage3Row: identity.Stage3Row,
            WouldChangeIf: DecisionContrast.Of(identity, new(subject, p, c.News, c.Case.AsOf), c.Case.Rules), IdentityDecision: identity.Decision,
            PairResult: h.PairResult, ReviewPriority: h.ReviewPriority, PairReasonCodes: h.PairReasonCodes, Leaning: h.Leaning, Disposition: h.Disposition,
            ReasonCodes: identity.ReasonCodes, DataQualityFindings: DataQualityFindings(c.Real.Subject, c.Real.Profile, identity), Sources: c.Sources, Summary: Summary(c))
        {
            EvidenceScore = ScoringRule.Account(ScoringRule.Identity(identity, !p.IsPersonRecord, ScoringRule.RecordSource(p.ProfileKey)), h.Conditions),
        };
    }

    private static AlertExplanation WithDigests(AlertExplanation alert, IReadOnlyList<NewsDigest> digests, int newsItems)
    {
        if (digests.Count != newsItems) throw new ArgumentException($"Expected one digest per news item of alert {alert.AlertNumber}.", nameof(digests));
        return alert with { NewsDigest = digests.Count > 0 ? digests[0] : null, MoreNewsDigests = digests.Count > 1 ? digests.Skip(1).ToList() : null };
    }

    private sealed record ComparedAlert(AnalysedCase Case, AlertResult Alert, IReadOnlyList<NewsItem> News, RealDates.Pair Real, List<ComparisonRow> Rows, string SubjectLabel,
        List<string> Categories, List<Evidence> Support, List<string> Unknown, List<ExplanationSource> Sources);

    private static ComparedAlert Compared(AlertResult h, AnalysedCase analysed)
    {
        var p = h.Profile;
        var news = CaseNews.Of(analysed.Input, p);
        var real = RealDates.Keep(new(analysed.Input.Subject, p, news, analysed.AsOf));
        var rows = Comparison(real, h.Identity.Evidence, analysed.AsOf);
        return new ComparedAlert(analysed, h, news, real, rows, ScreenedSubjectLabel(analysed.Input.Subject),
            p.Categories.Select(c => c.Subcategory is null ? c.Category : $"{c.Category} / {c.Subcategory}").ToList(),
            h.Identity.Evidence.Values.Where(v => v.IsSupport).ToList(),
            rows.Where(r => IsUnknown(r.Status)).Select(r => r.Field).ToList(),
            Sources(p, news, h.Conditions));
    }

    private static ExplanationSummary Summary(ComparedAlert c) => new(
        InternalData: InternalData(c.Real.Subject, c.SubjectLabel),
        ExternalData: ExternalData(c),
        AgreementsAndDifferences: AgreementsAndDifferences(c),
        KeyEvidenceOrGaps: KeyEvidence(c.Alert, c.Support, c.Case.Rules.MatchWeight),
        Conclusion: Conclusion(c.Alert));

    private static string ScreenedSubjectLabel(ScreenedSubject s)
    {
        var role = s.Role == SubjectRole.Customer ? SummarySentences.Customer : SummarySentences.RelatedParty(s.Relationship);
        return $"{role} {string.Join(" / ", s.Names)}";
    }

    private static bool IsUnknown(ComparisonStatus status) =>
        status is ComparisonStatus.SubjectMissing or ComparisonStatus.ProfileMissing or ComparisonStatus.Uncertain;

    private static List<string> DataQualityFindings(ScreenedSubject s, SourceProfile p, IdentityResult identity) =>
        Written(s.Findings).Concat(s.Addresses.Select(a => a.Detail).OfType<string>()).Concat(Written(p.Findings)).Concat(identity.Findings ?? []).Distinct().ToList();

    private static IEnumerable<string> Written(IEnumerable<Finding> findings) => findings.Select(f => f.ToString());

    private static List<RelatedParty> RelatedParties(ScreenedSubject s, SourceProfile p) =>
        (s.Relatives ?? []).Select(r => new RelatedParty(RelatedPartySide.Subject, r.Name, r.Relation, r.IsEntity))
            .Concat(p.Relationships.Select(r => new RelatedParty(RelatedPartySide.Profile, r.Name, r.Relation, r.IsEntity, r.ProfileId))).ToList();

    private static List<ExplanationSource> Sources(SourceProfile p, IReadOnlyList<NewsItem> news, IReadOnlyList<SourceCondition> conditions)
    {
        var sources = p.Sources.Select((x, i) => new ExplanationSource($"S{i + 1}", x.Id, x.Name, x.Url, x.PublishedOn, x.RetrievedOn, SourceUse.ProfileRecord, true)).ToList();
        foreach (var (n, i) in news.Select((n, i) => (n, i)))
            sources.Add(new ExplanationSource(CaseNews.SourceRef(p, i), n.SourceId(p.ProfileKey, i),
                SummarySentences.NewsSource(n.Publisher, n.Title), n.Url, n.PublishedOn?.ToString(), n.RetrievedOn,
                conditions.Any(c => c.Type == ListType.AdverseMedia) ? SourceUse.LegalStage : SourceUse.Context, true));
        if (p.Notes is not null)
            sources.Add(new ExplanationSource($"S{sources.Count + 1}", NewsItem.NotesSourceId(p.ProfileKey), "Watchlist ProfileNotes", null, null, null, SourceUse.ProfileRecord, true));
        return sources;
    }

    private static string? Gender(Gender? g) => g is { } known ? CodeCatalog.Name(known) : null;

    private static string Join(IEnumerable<string> values) => string.Join(SummarySentences.ListSeparator, values);

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    private static string OrMissing(string? s, string missing = SummarySentences.NotProvided) => string.IsNullOrEmpty(s) ? missing : s;
}
