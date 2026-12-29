using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.SharedKernel;

namespace Aml.Core.Cases.Explanation;

public sealed record AnalysedCase(CaseInput Input, CaseAnalysis Analysis, DateOnly AsOf, IdentityRules Rules, ModelInUse NewsModel)
{
    public IReadOnlyList<ReadArticle?> Articles(IReadOnlyList<IReadOnlyList<NewsDigest>> digests) =>
        [.. Analysis.Alerts.Select(alert => alert.Profile.ProfileKey).Zip(digests).SelectMany(x => Input.NewsOf(x.First).Zip(x.Second, (item, digest) =>
            x.First.IsDocumentFirm ? null : new ReadArticle(new(item.Text, item.PublishedOn, AsOf), digest.People, digest.Events)))];
}

public static class ExplanationBuilder
{
    public static CaseExplanation Build(AnalysedCase analysed, IReadOnlyList<IReadOnlyList<NewsDigest>> digests)
    {
        var analysis = analysed.Analysis;
        var alerts = analysis.Alerts.Select((_, i) => Alert(analysed, i, digests[i])).ToList();
        return new(alerts,
            null,
            analysis.DocumentsNotRead() is > 0 and var notRead ? notRead : null,
            NotCheckedWords.Said(analysis.JudgmentLookup),
            NotCheckedWords.Said(analysis.LatestSearch),
            SharedEvent.Among(analysed.Input, alerts));
    }

    private static AlertExplanation Alert(AnalysedCase analysed, int index, IReadOnlyList<NewsDigest> digests)
    {
        var (input, alert) = (analysed.Input, analysed.Analysis.Alerts[index]);
        var (identity, profile, key) = (alert.Identity, alert.Profile, alert.Profile.ProfileKey);
        var pair = new ExplainedPair(analysed, alert);
        var candidates = input.RowsOf(key);
        return new(index + 1, pair.SubjectLabel, key, profile.Names is [var name, ..] ? name : null,
            candidates.Select(r => r.MatchedName).Distinct().ToList(), candidates.Any(r => r.IsRca),
            pair.Categories, alert.Conditions, pair.News.Count > 0, pair.Comparison.Rows, Relationships(input.Subject, profile),
            identity.Evidence.Values.Where(e => e.IsSupport).ToList(), identity.Evidence.Values.Where(e => e.Status == ComparisonStatus.Conflict).ToList(),
            [.. pair.Comparison.Unknown()], identity.HardConflict, identity.Stage3Row, DecisionContrast.Of(identity, pair.Supplied, analysed.Rules), identity.Decision,
            alert.PairResult, alert.ReviewPriority, alert.PairReasonCodes, alert.Leaning, alert.Disposition,
            identity.ReasonCodes, pair.DataQualityFindings(), pair.Sources, pair.Summary(), digests)
        {
            EvidenceScore = new(ScoringPolicy.Note, ScoringRule.Identity(identity, !profile.IsPersonRecord, ScoringRule.RecordSource(key)), [.. alert.Conditions.Select(ScoringRule.Condition)]),
            ScreensRelatedParty = input.Subject.Role == SubjectRole.RelatedParty,
            NewsModelStanding = pair.NewsModelStanding,
        };
    }

    private static List<PartyRelationship> Relationships(ScreenedSubject subject, SourceProfile profile) =>
        (subject.Relatives ?? []).Select(r => new PartyRelationship(PartyRelationshipSide.Subject, r.Name, r.Relation, r.IsEntity))
            .Concat(profile.Relationships.Select(r => new PartyRelationship(PartyRelationshipSide.Profile, r.Name, r.Relation, r.IsEntity, r.ProfileId))).ToList();
}
