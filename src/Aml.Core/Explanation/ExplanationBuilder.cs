using Aml.Core.Assessment;
using Aml.Core.Cases;
using Aml.Core.Identity;
using Aml.Core.NameStatistics;
using Aml.Core.PublicText;
using Aml.Core.Retrieval;
using Aml.Core.Scoring;
using Aml.Core.Screening;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Explanation;

/// <summary>Builds the reviewer and audit view (pipeline-api-and-batch.md, explanation contents).</summary>
public static partial class ExplanationBuilder
{
    /// <param name="asOf">The analysis date: with it the age row also says the age on that day; without it only the birth date.</param>
    /// <param name="nameFrequency">As the analysis ran with (the contrast re-asks the direct name and birth match); the defaults when null.</param>
    /// <param name="matchWeight">As the analysis ran with (the contrast and the weight's threshold); the default set when null.</param>
    public static CaseExplanation Build(CaseInput input, CaseAnalysis analysis, IReadOnlyList<PairChange>? changes = null,
        IReadOnlyList<IReadOnlyList<NewsDigest>>? digests = null, DateOnly? asOf = null, NameFrequencyPolicy? nameFrequency = null, FellegiSunterParameters? matchWeight = null)
    {
        var weights = matchWeight ?? FellegiSunterParameters.Default;
        digests ??= CaseNews.Digests(input, analysis, asOf: asOf);
        if (digests.Count != analysis.Hits.Count)
            throw new ArgumentException("Expected one digest list per hit.", nameof(digests));

        var rowsByProfile = input.Rows.ToLookup(r => ProfileKeys.KeyOf(r.ProfileId));
        return new(CaseLifecycle.Aggregate(analysis),
            analysis.Hits.Select((h, i) => Hit(i + 1, input, h, rowsByProfile[h.Profile.ProfileKey].ToList(), digests[i], asOf, nameFrequency, weights)).ToList(),
            analysis.NotEvaluatedProfiles,
            input.ImportedDecisions,
            changes);
    }

    private static HitExplanation Hit(int number, CaseInput input, HitResult h, List<CandidateRow> candidateRows, IReadOnlyList<NewsDigest> digests, DateOnly? asOf,
        NameFrequencyPolicy? nameFrequency, FellegiSunterParameters weights)
    {
        var s = input.Subject;
        var p = h.Profile;
        var news = CaseNews.Of(input, p);
        if (digests.Count != news.Count)
            throw new ArgumentException($"Expected one digest per news item of hit {number}.", nameof(digests));

        var e = h.Identity.Evidence;
        var real = RealDates.Keep(s, p, news, asOf);
        var rows = Comparison(real.Subject, real.Profile, e, asOf);
        var subject = ScreenedSubjectLabel(s);
        var categories = p.Categories.Select(c => c.Subcategory is null ? c.Category : $"{c.Category} / {c.Subcategory}").ToList();
        var support = e.Values.Where(v => v.IsSupport).ToList();
        var unknown = rows.Where(r => IsUnknown(r.Status)).Select(r => r.Field).ToList();
        var sources = Sources(p, news, h.Conditions);

        return new HitExplanation(
            HitNumber: number,
            ScreenedSubject: subject,
            ProfileId: ProfileKeys.IdOf(p.ProfileKey),
            ProfileKey: p.ProfileKey,
            ProfileName: p.Names.Count > 0 ? p.Names[0] : null,
            MatchedNames: candidateRows.Select(r => r.MatchedName).Distinct().ToList(),
            IsRca: candidateRows.Any(r => r.IsRca),
            SourceCategories: categories,
            SourceConditions: h.Conditions,
            AttachedNews: news.Count > 0,
            Comparison: rows,
            RelatedParties: RelatedParties(s, p),
            Support: support,
            Conflicts: e.Values.Where(v => v.Status == ComparisonStatus.Conflict).ToList(),
            UnknownFields: unknown,
            HardConflict: h.Identity.HardConflict,
            Stage3Row: h.Identity.Stage3Row,
            WouldChangeIf: IdentityDecisionPolicy.Contrast(h.Identity, s, p, news, asOf, nameFrequency, weights),
            IdentityDecision: h.Identity.Decision,
            PairResult: h.PairResult,
            ReviewPriority: h.ReviewPriority,
            PairReasonCodes: h.PairReasonCodes,
            Disposition: h.Disposition,
            ReasonCodes: h.Identity.ReasonCodes,
            DataQualityFindings: DataQualityFindings(real.Subject, real.Profile, h.Identity),
            Sources: sources,
            Summary: new ExplanationSummary(
                InternalData: InternalData(real.Subject, subject),
                ExternalData: ExternalData(h with { Profile = real.Profile }, categories, sources, news, PageCandidates.Find(input, p.ProfileKey)?.Judgment),
                AgreementsAndDifferences: AgreementsAndDifferences(rows, unknown, h.Identity.Evidence, h.PairReasonCodes.Contains(AssessmentPolicy.AttachedNewsDisagreesWithProfile),
                    DeathBeforeAccountOpening(h.Identity, real), h.Identity.ReasonCodes.Contains(DirectNameBirthMatch.CommonName)),
                KeyEvidenceOrGaps: KeyEvidence(h, support, weights),
                Conclusion: Conclusion(h)),
            NewsDigest: digests.Count > 0 ? digests[0] : null)
        {
            MoreNewsDigests = digests.Count > 1 ? digests.Skip(1).ToList() : null,
            // From the same identity result and conditions the decision used; it decides nothing.
            EvidenceScore = ScoringRule.Account(h.Identity, h.Conditions, entityRecord: !p.IsPersonRecord, fromPage: ProfileKeys.IsWeb(p.ProfileKey)),
        };
    }

    /// <summary>The DEATH_BEFORE_ACCOUNT_OPENING sentence, when the pair carries that code; else null.</summary>
    private static string? DeathBeforeAccountOpening(IdentityResult identity, RealDates.Pair real) =>
        identity.ReasonCodes.Contains(ReasonCodes.DeathBeforeAccountOpening)
            ? $"名單記載死亡日期 {real.Profile.DateOfDeath}，早於客戶開戶日期 {real.Subject.AccountOpenedOn}；已故者不能開戶，可能是另一人，未自動判定，請覆核"
            : null;

    private static string ScreenedSubjectLabel(ScreenedSubject s)
    {
        var role = s.Role == SubjectRole.Customer ? "客戶" : $"關聯人（{s.Relationship}）";
        return $"{role} {string.Join(" / ", s.Names)}";
    }

    private static bool IsUnknown(ComparisonStatus status) =>
        status is ComparisonStatus.SubjectMissing or ComparisonStatus.ProfileMissing or ComparisonStatus.Uncertain;

    private static List<string> DataQualityFindings(ScreenedSubject s, SourceProfile p, IdentityResult identity) =>
        s.Findings.Concat(s.Addresses.Select(a => a.Detail).OfType<string>()).Concat(p.Findings).Concat(identity.Findings ?? []).Distinct().ToList();

    private static List<RelatedParty> RelatedParties(ScreenedSubject s, SourceProfile p) =>
        (s.Relatives ?? []).Select(r => new RelatedParty("SUBJECT", r.Name, r.Relation, r.IsEntity))
            .Concat(p.Relationships.Select(r => new RelatedParty("PROFILE", r.Name, r.Relation, r.IsEntity, r.ProfileId))).ToList();

    // The Profile's own sources, each news item in order (NewsItem.SourceId: the first without a document ID is <key>#news,
    // the n-th <key>#news-n; text-read evidence names the same ids), then the Profile's notes, which are part of the record itself.
    private static List<ExplanationSource> Sources(SourceProfile p, IReadOnlyList<NewsItem> news, IReadOnlyList<SourceCondition> conditions)
    {
        var sources = p.Sources.Select((x, i) => new ExplanationSource($"S{i + 1}", x.Id, x.Name, x.Url, x.PublishedOn, x.RetrievedOn, SourceUse.ProfileRecord, true)).ToList();
        foreach (var (n, i) in news.Select((n, i) => (n, i)))
            sources.Add(new ExplanationSource(CaseNews.SourceRef(p, i), n.SourceId(p.ProfileKey, i),
                $"{n.Publisher}：{n.Title}", n.Url, n.PublishedOn?.ToString(), n.RetrievedOn,
                conditions.Any(c => c.Type == ListType.AdverseMedia) ? SourceUse.LegalStage : SourceUse.Context, true));
        if (p.Notes is not null)
            sources.Add(new ExplanationSource($"S{sources.Count + 1}", NewsItem.NotesSourceId(p.ProfileKey), "Watchlist ProfileNotes", null, null, null, SourceUse.ProfileRecord, true));
        return sources;
    }

    private static string? Gender(Gender? g) => g switch { Shared.Gender.Male => "男", Shared.Gender.Female => "女", _ => null };

    private static string Join(IEnumerable<string> values) => string.Join("、", values);

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    private static string OrMissing(string? s, string missing = "未提供") => string.IsNullOrEmpty(s) ? missing : s;
}
