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
using static Aml.Core.Cases.Explanation.ExplanationSummaries;

namespace Aml.Core.Cases.Explanation;

public sealed record AnalysedCase(CaseInput Input, CaseAnalysis Analysis, DateOnly? AsOf, IdentityRules Rules);

public static class ExplanationBuilder
{
    public static CaseExplanation Build(AnalysedCase analysed, IReadOnlyList<IReadOnlyList<NewsDigest>> digests)
    {
        var analysis = analysed.Analysis;
        return new(analysis.Alerts.Select((_, i) => Alert(analysed, i, digests[i])).ToList(),
            null,
            RequestedDocuments.NotRead(analysis.RequestedDocuments) is > 0 and var notRead ? notRead : null,
            NotCheckedWords.Said(analysis.JudgmentLookup),
            NotCheckedWords.Said(analysis.LatestSearch));
    }

    private static AlertExplanation Alert(AnalysedCase analysed, int index, IReadOnlyList<NewsDigest> digests)
    {
        var (input, alert) = (analysed.Input, analysed.Analysis.Alerts[index]);
        var (identity, profile, key, news) = (alert.Identity, alert.Profile, alert.Profile.ProfileKey, CaseNews.Of(input, alert.Profile));
        var supplied = new ScreenedPair(input.Subject, profile, news, analysed.AsOf);
        var kept = RealDates.Keep(supplied).Kept;
        var candidates = input.Rows.Where(r => ProfileKey.Of(r.ProfileId) == key).ToList();
        var rows = ComparisonRows.Of(kept, identity.Evidence);
        var sources = Sources(alert, news);
        var external = key.IsDocumentFirm
            ? FirmOnPage(alert, DocumentCandidates.Find(input, key)?.PageJudgment, sources)
            : ExternalData(kept, alert, sources);
        var summary = new ExplanationSummary(InternalData(kept.Subject), external, string.Concat(Remarks(kept, identity).Select(SummarySentences.Sentence)) + AgreementsAndDifferences(alert, rows),
            WeightConclusion(identity, analysed.Rules.MatchWeight) + KeyEvidence(alert), DecidedIdentity(alert) + Conclusion(alert) + Disposition(alert.Disposition));
        return new(index + 1, SubjectLabel(input.Subject), key, profile.Names is [var name, ..] ? name : null,
            candidates.Select(r => r.MatchedName).Distinct().ToList(), candidates.Any(r => r.IsRca),
            Categories(profile), alert.Conditions, news.Count > 0, rows, RelatedParties(input.Subject, profile),
            identity.Evidence.Values.Where(e => e.IsSupport).ToList(), identity.Evidence.Values.Where(e => e.Status == ComparisonStatus.Conflict).ToList(),
            Unknown(rows), identity.HardConflict, identity.Stage3Row, DecisionContrast.Of(identity, supplied, analysed.Rules), identity.Decision,
            alert.PairResult, alert.ReviewPriority, alert.PairReasonCodes, alert.Leaning, alert.Disposition,
            identity.ReasonCodes, DataQualityFindings(kept, identity), sources, summary, digests)
        { EvidenceScore = new(ScoringPolicy.Note, ScoringRule.Identity(identity, !profile.IsPersonRecord, ScoringRule.RecordSource(key)), [.. alert.Conditions.Select(ScoringRule.Condition)]) };
    }

    private static List<ExplanationSource> Sources(AlertResult alert, IReadOnlyList<NewsItem> news)
    {
        var profile = alert.Profile;
        var newsUse = alert.Conditions.Any(c => c.Type == ListType.AdverseMedia) ? SourceUse.LegalStage : SourceUse.Context;
        List<ExplanationSource> sources =
        [
            .. profile.Sources.Select((s, i) => new ExplanationSource($"S{i + 1}", s.Id, s.Name, s.Url, s.PublishedOn, s.RetrievedOn, SourceUse.ProfileRecord, true)),
            .. news.Select((n, i) => new ExplanationSource(CaseNews.SourceRef(profile, i), n.SourceId(profile.ProfileKey, i), SummarySentences.NewsSource(n.Publisher, n.Title),
                n.Url, n.PublishedOn?.ToString(), n.RetrievedOn, newsUse, true)),
        ];
        if (profile.Notes is not null)
            sources.Add(new($"S{sources.Count + 1}", NewsItem.NotesSourceId(profile.ProfileKey), SummarySentences.ProfileNotes, null, null, null, SourceUse.ProfileRecord, true));
        return sources;
    }

    private static List<string> DataQualityFindings(ScreenedPair kept, IdentityResult identity) =>
        kept.Subject.Findings.Select(f => f.ToString()).Concat(kept.Subject.Addresses.Select(a => a.Detail).OfType<string>())
            .Concat(kept.Profile.Findings.Select(f => f.ToString())).Concat(identity.Findings ?? []).Distinct().ToList();

    private static List<RelatedParty> RelatedParties(ScreenedSubject subject, SourceProfile profile) =>
        (subject.Relatives ?? []).Select(r => new RelatedParty(RelatedPartySide.Subject, r.Name, r.Relation, r.IsEntity))
            .Concat(profile.Relationships.Select(r => new RelatedParty(RelatedPartySide.Profile, r.Name, r.Relation, r.IsEntity, r.ProfileId))).ToList();
}
