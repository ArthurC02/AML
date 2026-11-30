using Aml.Core.Cases;
using Aml.Core.Codes;
using Aml.Core.Identity;
using Aml.Core.Ports;
using Aml.Core.Retrieval;
using Aml.Core.Screening;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Explanation;

/// <summary>Builds the reviewer and audit view (pipeline-api-and-batch.md, explanation contents).</summary>
public static partial class ExplanationBuilder
{
    private const int MaskKeptPrefix = 3;
    private const int MaskKeptSuffix = 2;

    /// <param name="asOf">The analysis date: with it the age row also says the age on that day; without it only the birth date.</param>
    public static CaseExplanation Build(CaseInput input, CaseAnalysis analysis, IReadOnlyList<PairChange>? changes = null, INewsModel? newsModel = null, DateOnly? asOf = null)
    {
        var rowsByProfile = input.Rows.ToLookup(r => ProfileKeys.KeyOf(r.ProfileId));
        return new(CaseLifecycle.Aggregate(analysis),
            analysis.Hits.Select((h, i) => Hit(i + 1, input, h, rowsByProfile[h.Profile.ProfileKey].ToList(), newsModel, asOf)).ToList(),
            analysis.NotEvaluatedProfiles,
            input.ImportedDecisions,
            changes);
    }

    private static HitExplanation Hit(int number, CaseInput input, HitResult h, List<CandidateRow> candidateRows, INewsModel? newsModel, DateOnly? asOf)
    {
        var s = input.Subject;
        var p = h.Profile;
        var e = h.Identity.Evidence;
        var rows = Comparison(s, p, e, asOf);
        var subject = ScreenedSubjectLabel(s);
        var categories = p.Categories.Select(c => c.Subcategory is null ? c.Category : $"{c.Category} / {c.Subcategory}").ToList();
        var support = e.Values.Where(v => v.IsSupport).ToList();
        var unknown = rows.Where(r => IsUnknown(r.Status)).Select(r => r.Field).ToList();
        IReadOnlyList<NewsItem> news = Pages.PageCandidates.Find(input, p.ProfileKey) is var (page, person) ? [Pages.PageCandidates.News(page, person)]
            : input.NewsByProfileId.GetValueOrDefault(ProfileKeys.IdOf(p.ProfileKey)) ?? [];
        var sources = Sources(p, news, h.Conditions);
        // One digest per news item, each citing its own source; the news sources follow the Profile's own, in item order.
        var newsRefs = sources.Where(x => x.UsedFor != SourceUse.ProfileRecord).Select(x => x.Ref).ToList();
        var digests = news.Select((n, i) => NewsDigests.Build(n, p.Names, newsRefs[i], newsModel)!).ToList();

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
            WouldChangeIf: IdentityDecisionPolicy.Contrast(h.Identity),
            IdentityDecision: h.Identity.Decision,
            PairResult: h.PairResult,
            ReviewPriority: h.ReviewPriority,
            PairReasonCodes: h.PairReasonCodes,
            Disposition: h.Disposition,
            ReasonCodes: h.Identity.ReasonCodes,
            DataQualityFindings: DataQualityFindings(s, p),
            Sources: sources,
            Summary: new ExplanationSummary(
                InternalData: InternalData(s, subject),
                ExternalData: ExternalData(h, categories, sources, news),
                AgreementsAndDifferences: AgreementsAndDifferences(rows, unknown, h.Identity.Evidence, h.PairReasonCodes.Contains(AssessmentPolicy.AttachedNewsDisagreesWithProfile),
                    h.Identity.ReasonCodes.Contains(ReasonCodes.DeathBeforeAccountOpening) ? $"名單記載死亡日期 {p.DateOfDeath}，早於客戶開戶日期 {s.AccountOpenedOn}；已故者不能開戶，可能是另一人，未自動判定，請覆核" : null),
                KeyEvidenceOrGaps: KeyEvidence(h, support),
                Conclusion: Conclusion(h)),
            NewsDigest: digests.FirstOrDefault())
        {
            MoreNewsDigests = digests.Count > 1 ? digests[1..] : null,
        };
    }

    private static string ScreenedSubjectLabel(ScreenedSubject s)
    {
        var role = s.Role == SubjectRole.Customer ? "客戶" : $"關聯人（{s.Relationship}）";
        return $"{role} {string.Join(" / ", s.Names)}";
    }

    private static bool IsUnknown(ComparisonStatus status) =>
        status is ComparisonStatus.SubjectMissing or ComparisonStatus.ProfileMissing or ComparisonStatus.Uncertain;

    private static List<string> DataQualityFindings(ScreenedSubject s, SourceProfile p) =>
        s.Findings.Concat(s.Addresses.Select(a => a.Detail).OfType<string>()).Concat(p.Findings).Distinct().ToList();

    private static List<RelatedParty> RelatedParties(ScreenedSubject s, SourceProfile p) =>
        (s.Relatives ?? []).Select(r => new RelatedParty("SUBJECT", r.Name, r.Relation, r.IsEntity))
            .Concat(p.Relationships.Select(r => new RelatedParty("PROFILE", r.Name, r.Relation, r.IsEntity, r.ProfileId))).ToList();

    // The Profile's own sources, each news item in order (the first without a document ID is <key>#news, the n-th <key>#news-n),
    // then the Profile's notes, which are part of the record itself.
    private static List<ExplanationSource> Sources(SourceProfile p, IReadOnlyList<NewsItem> news, IReadOnlyList<SourceCondition> conditions)
    {
        var sources = p.Sources.Select((x, i) => new ExplanationSource($"S{i + 1}", x.Id, x.Name, x.Url, x.PublishedOn, x.RetrievedOn, SourceUse.ProfileRecord, true)).ToList();
        foreach (var (n, i) in news.Select((n, i) => (n, i)))
            sources.Add(new ExplanationSource($"S{sources.Count + 1}", n.DocumentId ?? (i == 0 ? $"{p.ProfileKey}#news" : $"{p.ProfileKey}#news-{i + 1}"),
                $"{n.Publisher}：{n.Title}", n.Url, n.PublishedOn?.ToString(), n.RetrievedOn,
                conditions.Any(c => c.Type == ListType.AdverseMedia) ? SourceUse.LegalStage : SourceUse.Context, true));
        if (p.Notes is not null)
            sources.Add(new ExplanationSource($"S{sources.Count + 1}", $"{p.ProfileKey}#notes", "Watchlist ProfileNotes", null, null, null, SourceUse.ProfileRecord, true));
        return sources;
    }

    public static string Mask(string value) =>
        value.Length <= MaskKeptPrefix + MaskKeptSuffix
            ? new string('*', value.Length)
            : value[..MaskKeptPrefix] + new string('*', value.Length - MaskKeptPrefix - MaskKeptSuffix) + value[^MaskKeptSuffix..];

    private static string? Gender(Gender? g) => g switch { Shared.Gender.Male => "男", Shared.Gender.Female => "女", _ => null };

    private static string Join(IEnumerable<string> values) => string.Join("、", values);

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    private static string OrMissing(string? s, string missing = "未提供") => string.IsNullOrEmpty(s) ? missing : s;
}
