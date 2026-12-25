using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases.Explanation;

/// <summary>The audit view (pipeline-api-and-batch.md, explanation contents).</summary>
public static partial class ExplanationBuilder
{
    /// <param name="asOf">Without it the age row says only the birth date.</param>
    /// <param name="rules">As the analysis ran with: the contrast re-asks the direct name and birth match.</param>
    public static CaseExplanation Build(CaseInput input, CaseAnalysis analysis, IReadOnlyList<PairChange>? changes = null,
        IReadOnlyList<IReadOnlyList<NewsDigest>>? digests = null, DateOnly? asOf = null, IdentityRules? rules = null)
    {
        digests ??= CaseNews.Digests(input, analysis, asOf: asOf);
        if (digests.Count != analysis.Hits.Count)
            throw new ArgumentException("Expected one digest list per hit.", nameof(digests));

        var explained = new ExplainedCase(input, input.Rows.ToLookup(r => ProfileKey.Of(r.ProfileId)), asOf, rules ?? IdentityRules.Default);
        return new(CaseLifecycle.Aggregate(analysis),
            analysis.Hits.Select((h, i) => Hit(i + 1, h, digests[i], explained)).ToList(),
            analysis.NotEvaluatedProfiles,
            input.ImportedDecisions,
            changes,
            RequestedPages.NotRead(analysis.RequestedPages) is > 0 and var notRead ? notRead : null,
            JudgmentLookupWords.Said(analysis.JudgmentLookup),
            SearchWords.Said(analysis.LatestSearch));
    }

    private sealed record ExplainedCase(CaseInput Input, ILookup<ProfileKey, CandidateRow> RowsByProfile, DateOnly? AsOf, IdentityRules Rules);

    private static HitExplanation Hit(int number, HitResult h, IReadOnlyList<NewsDigest> digests, ExplainedCase explained)
    {
        var p = h.Profile;
        var news = CaseNews.Of(explained.Input, p);
        if (digests.Count != news.Count)
            throw new ArgumentException($"Expected one digest per news item of hit {number}.", nameof(digests));

        var c = Compared(h, news, explained);
        var candidateRows = explained.RowsByProfile[p.ProfileKey].ToList();
        return new HitExplanation(
            HitNumber: number,
            ScreenedSubject: c.SubjectLabel,
            ProfileId: p.ProfileKey.Id,
            ProfileKey: p.ProfileKey,
            ProfileName: p.Names.Count > 0 ? p.Names[0] : null,
            MatchedNames: candidateRows.Select(r => r.MatchedName).Distinct().ToList(),
            IsRca: candidateRows.Any(r => r.IsRca),
            SourceCategories: c.Categories,
            SourceConditions: h.Conditions,
            AttachedNews: news.Count > 0,
            Comparison: c.Rows,
            RelatedParties: RelatedParties(explained.Input.Subject, p),
            Support: c.Support,
            Conflicts: h.Identity.Evidence.Values.Where(v => v.Status == ComparisonStatus.Conflict).ToList(),
            UnknownFields: c.Unknown,
            HardConflict: h.Identity.HardConflict,
            Stage3Row: h.Identity.Stage3Row,
            WouldChangeIf: DecisionContrast.Of(h.Identity, explained.Input.Subject, p, news, explained.AsOf, explained.Rules),
            IdentityDecision: h.Identity.Decision,
            PairResult: h.PairResult,
            ReviewPriority: h.ReviewPriority,
            PairReasonCodes: h.PairReasonCodes,
            Leaning: h.Leaning,
            Disposition: h.Disposition,
            ReasonCodes: h.Identity.ReasonCodes,
            DataQualityFindings: DataQualityFindings(c.Real.Subject, c.Real.Profile, h.Identity),
            Sources: c.Sources,
            Summary: Summary(c, explained),
            NewsDigest: digests.Count > 0 ? digests[0] : null)
        {
            MoreNewsDigests = digests.Count > 1 ? digests.Skip(1).ToList() : null,
            // From the same identity result and conditions the decision used; it decides nothing.
            EvidenceScore = ScoringRule.Account(h.Identity, h.Conditions, entityRecord: !p.IsPersonRecord, fromPage: p.ProfileKey.IsOfDocument),
        };
    }

    private sealed record ComparedHit(HitResult Hit, IReadOnlyList<NewsItem> News, RealDates.Pair Real, List<ComparisonRow> Rows, string SubjectLabel,
        List<string> Categories, List<Evidence> Support, List<string> Unknown, List<ExplanationSource> Sources);

    private static ComparedHit Compared(HitResult h, IReadOnlyList<NewsItem> news, ExplainedCase explained)
    {
        var p = h.Profile;
        var real = RealDates.Keep(explained.Input.Subject, p, news, explained.AsOf);
        var rows = Comparison(real.Subject, real.Profile, h.Identity.Evidence, explained.AsOf);
        return new ComparedHit(h, news, real, rows, ScreenedSubjectLabel(explained.Input.Subject),
            p.Categories.Select(c => c.Subcategory is null ? c.Category : $"{c.Category} / {c.Subcategory}").ToList(),
            h.Identity.Evidence.Values.Where(v => v.IsSupport).ToList(),
            rows.Where(r => IsUnknown(r.Status)).Select(r => r.Field).ToList(),
            Sources(p, news, h.Conditions));
    }

    private static ExplanationSummary Summary(ComparedHit c, ExplainedCase explained)
    {
        var h = c.Hit;
        return new ExplanationSummary(
            InternalData: InternalData(c.Real.Subject, c.SubjectLabel),
            ExternalData: ExternalData(h with { Profile = c.Real.Profile }, c.Categories, c.Sources, c.News, PageCandidates.Find(explained.Input, h.Profile.ProfileKey)?.Judgment),
            AgreementsAndDifferences: AgreementsAndDifferences(c.Rows, c.Unknown, h.Identity.Evidence, NewsItem.NotesSourceId(h.Profile.ProfileKey),
                h.PairReasonCodes.Contains(AssessmentPolicy.AttachedNewsDisagreesWithProfile),
                DeathBeforeAccountOpening(h.Identity, c.Real), h.Identity.ReasonCodes.Contains(DirectNameBirthMatch.CommonName)),
            KeyEvidenceOrGaps: KeyEvidence(h, c.Support, explained.Rules.MatchWeight),
            Conclusion: Conclusion(h));
    }

    /// <summary>The DEATH_BEFORE_ACCOUNT_OPENING sentence, when the pair carries that code; else null.</summary>
    private static string? DeathBeforeAccountOpening(IdentityResult identity, RealDates.Pair real) =>
        identity.ReasonCodes.Contains(ReasonCodes.DeathBeforeAccountOpening)
            ? SummarySentences.DeathBeforeAccountOpening(real.Profile.DateOfDeath, real.Subject.AccountOpenedOn)
            : null;

    private static string ScreenedSubjectLabel(ScreenedSubject s)
    {
        var role = s.Role == SubjectRole.Customer ? SummarySentences.Customer : SummarySentences.RelatedParty(s.Relationship);
        return $"{role} {string.Join(" / ", s.Names)}";
    }

    private static bool IsUnknown(ComparisonStatus status) =>
        status is ComparisonStatus.SubjectMissing or ComparisonStatus.ProfileMissing or ComparisonStatus.Uncertain;

    private static List<string> DataQualityFindings(ScreenedSubject s, SourceProfile p, IdentityResult identity) =>
        s.Findings.Concat(s.Addresses.Select(a => a.Detail).OfType<string>()).Concat(p.Findings).Concat(identity.Findings ?? []).Distinct().ToList();

    private static List<RelatedParty> RelatedParties(ScreenedSubject s, SourceProfile p) =>
        (s.Relatives ?? []).Select(r => new RelatedParty(RelatedPartySide.Subject, r.Name, r.Relation, r.IsEntity))
            .Concat(p.Relationships.Select(r => new RelatedParty(RelatedPartySide.Profile, r.Name, r.Relation, r.IsEntity, r.ProfileId))).ToList();

    // Text-read evidence names the same news source ids; the notes are part of the record itself.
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
