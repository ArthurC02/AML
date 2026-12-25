using System.Globalization;
using System.Text;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;

namespace Aml.Core.Cases.Explanation;

public static partial class ExplanationBuilder
{
    private static string InternalData(ScreenedSubject s, string subject) =>
        SummarySentences.InternalData(subject, OrMissing(s.DateOfBirth?.ToString()), OrMissing(Join(s.Nationalities)), OrMissing(Gender(s.Gender)),
            s.Document is null ? SummarySentences.NotProvided : SummarySentences.Provided);

    private static string ExternalData(HitResult h, List<string> categories, List<ExplanationSource> sources, IReadOnlyList<NewsItem> news, PublicTextReading.Pages.PageJudgment? judgment)
    {
        var p = h.Profile;
        var hasNews = news.Count > 0;
        var conditions = Join(h.Conditions.Select(Condition));
        if (p.ProfileKey.IsPageFirm)
            return SummarySentences.PageFirmData(p.ProfileKey, Cite(sources), OrMissing(judgment?.Category is { } c ? EnumCodes.Code(c) : null),
                OrMissing(judgment?.Tier is { } t ? EnumCodes.Code(t) : null), conditions);
        if (p.ProfileKey.IsOfDocument)
            return SummarySentences.PagePersonData(p.ProfileKey, Cite(sources), conditions, hasNews ? news[0].UpdatedOn : null,
                p.Findings.Contains(Findings.ModelRead) ? Findings.ModelRead : null);
        return SummarySentences.ProfileData(p.ProfileKey, Join(categories), Cite(sources.Where(x => x.UsedFor == SourceUse.ProfileRecord)), conditions,
            OrMissing(Join(p.DatesOfBirth.Select(d => d.ToString()))), OrMissing(Join(p.Citizenship)), OrMissing(Gender(p.Gender)),
            hasNews ? Cite(sources.Where(x => x.UsedFor != SourceUse.ProfileRecord)) : null);
    }

    // What attached news states next to the name has no row of its own: a conflict there is named in the summary.
    private static readonly (EvidenceGroup Group, string Label)[] NewsStated =
        [.. new[] { EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate, EvidenceGroup.StatedGender }.Select(g => (g, GroupWords(g)))];

    private static string AgreementsAndDifferences(List<ComparisonRow> rows, List<string> unknown, IReadOnlyDictionary<EvidenceGroup, Evidence> e, string notesSource, bool newsDisagrees, string? deathFirst,
        bool commonName = false)
    {
        // The signals said in full, each with its code, before the lists; the conflicts some of them also lead or join.
        var said = new List<string>();
        var conflicts = new List<string>();
        // The advisory age hint leads: nothing concluded on it, so it is the one thing a person must read.
        if (e.GetValueOrDefault(EvidenceGroup.TemporalRole) is { Detail: ReasonCodes.AgeImplausibleAtDocument, Note: { } hint } age)
        {
            said.Add(hint);
            conflicts.Add(age.Sources?.Contains(notesSource) == true ? SummarySentences.NotesAge : SummarySentences.NewsDateAge);
        }
        conflicts.AddRange(rows.Where(r => r.Status == ComparisonStatus.Conflict).Select(r => r.Field));
        conflicts.AddRange(NewsStated.Where(n => e.GetValueOrDefault(n.Group)?.Status == ComparisonStatus.Conflict).Select(n => n.Label));
        if (e.GetValueOrDefault(EvidenceGroup.Name) is { Note: { } native } name && NativeNames.In(name))
            said.Add(SummarySentences.Noted(native, ReasonCodes.NativeNameConflict));
        if (EvidenceBuilder.NotesBirthDiffers(e))
        {
            said.Add(SummarySentences.Noted(e[EvidenceGroup.DateOfBirth].Note, ReasonCodes.NotesBirthDateConflict));
            // Noted on the DOB row, whose status stays PROFILE_MISSING.
            conflicts.Add(SummarySentences.NotesBirthDate);
        }
        if (EvidenceBuilder.CalendarYearPattern(e))
            said.Add(SummarySentences.Noted(e[EvidenceGroup.DateOfBirth].Note, ReasonCodes.DobCalendarYearPattern));
        if (deathFirst is not null)
        {
            said.Add(SummarySentences.Noted(deathFirst, ReasonCodes.DeathBeforeAccountOpening));
            conflicts.Add(SummarySentences.DeathAndAccountOpening);
        }
        if (commonName && e.GetValueOrDefault(EvidenceGroup.Name)?.Note is { } numbers)
            said.Add(SummarySentences.CommonName(numbers, DirectNameBirthMatch.CommonName));

        // The rows show no conflict, so news disagreeing with an agreeing field is said in words, only with its reason code.
        var disagreeing = !newsDisagrees ? "" : Join(NewsStated
            .Where(n => e.GetValueOrDefault(n.Group) is { Status: ComparisonStatus.Uncertain, Detail: ReasonCodes.NewsBirthDateDifference or ReasonCodes.NewsGenderDifference })
            .Select(n => n.Label));
        return string.Concat(said.Select(SummarySentences.Sentence))
            + SummarySentences.ComparedFields(
                OrMissing(Join(rows.Where(r => r.Status is ComparisonStatus.Exact or ComparisonStatus.Partial).Select(r => r.Field)), SummarySentences.None),
                OrMissing(Join(conflicts), SummarySentences.None),
                OrMissing(Join(unknown), SummarySentences.None))
            + (disagreeing.Length > 0 ? SummarySentences.SourcesDisagree(disagreeing) : "");
    }

    // Said in words first; every code stays, in brackets, so the sentence can still be traced to /api/v1/codes.
    private static string Conclusion(HitResult h) =>
        (h.Identity.Decision == IdentityDecision.Match
            ? (h.Identity.ReasonCodes is [var first, ..] ? first : null) switch
            {
                ReasonCodes.FsWeightMatch => SummarySentences.MatchByWeight(ReasonCodes.FsWeightMatch),
                DirectNameBirthMatch.Reason => SummarySentences.MatchByNameAndBirth(h.Identity.Evidence.GetValueOrDefault(EvidenceGroup.Name)?.Note),
                DirectDocumentMatch.Reason => SummarySentences.MatchByDocument,
                DirectDocumentBirthMatch.Reason => SummarySentences.MatchByDocumentAndBirth(
                    h.Identity.Evidence.GetValueOrDefault(EvidenceGroup.Document)?.Note, h.Identity.Evidence.GetValueOrDefault(EvidenceGroup.Name)?.Detail),
                ReasonCodes.DirectEntityIdentifierMatch =>
                    (h.Identity.Evidence.GetValueOrDefault(EvidenceGroup.EntityIdentifier)?.Detail == EvidenceDetails.SameImoNumber
                        ? SummarySentences.MatchByImoNumber
                        : SummarySentences.MatchByRegistration)
                    + (h.Identity.Evidence.GetValueOrDefault(EvidenceGroup.EntityIdentifier)?.Note is { } differ ? SummarySentences.InBrackets(differ) : ""),
                var code => throw new InvalidOperationException($"No MATCH rule is named {code}."),
            }
            : SummarySentences.Decided(IdentityWords(h.Identity.Decision, entity: !h.Profile.IsPersonRecord), EnumCodes.Code(h.Identity.Decision),
                h.Identity.HardConflict is { } hc ? SummarySentences.HardConflictBasis(hc)
                    : h.Identity.ReasonCodes is [ReasonCodes.FsWeightNoMatch, ..] ? SummarySentences.WeightBasis(ReasonCodes.FsWeightNoMatch)
                    : h.Identity.Stage3Row is { } row ? SummarySentences.Stage3Basis(row) : h.Identity.ReasonCodes[0]))
        + SummarySentences.PairResult(ResultLabels.Of(h.PairResult, h.Leaning), EnumCodes.Code(h.PairResult))
        + (h.ReviewPriority is { } pr ? SummarySentences.ReviewPriority(CodeCatalog.Worded(pr)) : "")
        + SummarySentences.Reasons(Join(h.Identity.ReasonCodes.Concat(h.PairReasonCodes).Select(CodeCatalog.Worded)))
        + (h.Identity.Decision == IdentityDecision.Match ? SummarySentences.HumansDispose : "")
        + Disposition(h.Disposition);

    // An entity record (the entity decision) is worded as an entity, a Person record as a person.
    private static string IdentityWords(IdentityDecision d, bool entity)
    {
        var same = entity ? SummarySentences.SameEntity : SummarySentences.SamePerson;
        return d switch
        {
            IdentityDecision.Match => SummarySentences.Is(same),
            IdentityDecision.ProbableMatch => SummarySentences.ProbablyIs(same),
            IdentityDecision.NoMatch => SummarySentences.IsNot(same),
            _ => SummarySentences.CannotTell(same),
        };
    }

    private static string GroupWords(EvidenceGroup g) => CodeCatalog.Name(g);

    private static string Cite(IEnumerable<ExplanationSource> sources) => string.Concat(sources.Select(x => $"[{x.Ref}]"));

    /// <summary>As a reader checks it: each deciding group's level and weight, the total against the threshold, the version.</summary>
    private static string? WeightConclusion(IdentityResult r, FellegiSunterParameters weights)
    {
        if (r.MatchWeight is not { } w || r.ReasonCodes.Count == 0) return null;
        static string Bits(double x) => x.ToString("0.00", CultureInfo.InvariantCulture);
        string Term(MatchWeightTerm t) => SummarySentences.WeightTerm(EnumCodes.TryParseCode<EvidenceGroup>(t.Level.Split(':')[0], out var g) ? GroupWords(g) : t.Level,
            t.Level, Bits(t.Weight), t.USource, t.ParametersFrom);
        return r.ReasonCodes[0] switch
        {
            ReasonCodes.FsWeightNoMatch => SummarySentences.NoMatchByWeight(ReasonCodes.FsWeightNoMatch, Join(w.Terms.Where(t => t.Weight <= weights.InformativeNegativeWeight).Select(Term)),
                Bits(w.Total), weights.NoMatchAtOrBelow is { } low ? Bits(low) : null, w.ParameterVersion),
            ReasonCodes.FsWeightMatch => SummarySentences.MatchByWeightTerms(ReasonCodes.FsWeightMatch, Join(w.Terms.Where(t => t.Weight > 0).Select(Term)),
                Bits(w.Total), weights.MatchAtOrAbove is { } high ? Bits(high) : null, w.ParameterVersion),
            _ => null,
        };
    }

    private static string KeyEvidence(HitResult h, List<Evidence> support, FellegiSunterParameters weights)
    {
        var sb = new StringBuilder();
        sb.Append(WeightConclusion(h.Identity, weights));
        if (h.Identity.HardConflict is { } hc)
            sb.Append(SummarySentences.HardConflict(hc, !HardConflictGate.ValidatedReasonCodes.Contains(hc) ? SummarySentences.RuleNotValidated
                : h.Identity.ReasonCodes.Contains(ReasonCodes.SourceQualityDowngrade) ? SummarySentences.SourceQualityHoldsReview
                : SummarySentences.Excludes));
        sb.Append(support.Count == 0
            ? h.Profile.ProfileKey.IsPageFirm ? SummarySentences.PageFirmNoSupport : SummarySentences.NoSupport
            : SummarySentences.Support(Join(support.Select(v => SummarySentences.SupportItem(GroupWords(v.Group), EnumCodes.Code(v.Group), EnumCodes.Code(v.Strength),
                v.Detail is null ? null : CodeCatalog.Worded(v.Detail))))));
        if (h.Identity.ReasonCodes.Contains(ReasonCodes.NoBilateralDirectIdentifier))
            sb.Append(SummarySentences.NoBilateralDirectIdentifier);
        if (h.PairReasonCodes.Contains(AssessmentPolicy.SubjectKeyDataMissing))
            sb.Append(SummarySentences.KeyDataMissing(CodeCatalog.Worded(AssessmentPolicy.SubjectKeyDataMissing), Join(h.Identity.MissingKeyFields!.Select(GroupWords))));
        return sb.ToString();
    }

    // Advisory only: the final selection happens outside the system (docs/decisions.md#identity-and-identification).
    private static string Disposition(DispositionRecommendation d) =>
        (d.Recommendation is { } r
            ? SummarySentences.Recommended(CodeCatalog.Name(r), EnumCodes.Code(r), Join(d.ReasonCodes.Select(CodeCatalog.Worded)))
            : SummarySentences.NoRecommendation(Join(d.ReasonCodes.Select(CodeCatalog.Worded))))
        + (d.PendingChecks.Count > 0 ? SummarySentences.PendingChecks(Join(d.PendingChecks.Select(CodeCatalog.Worded))) : "");

    private static string Condition(SourceCondition c)
    {
        var parts = new List<string>();
        if (c.RiskCategories.Count > 0) parts.Add(Join(c.RiskCategories));
        var stageShown = c.LegalStage != LegalStage.Unknown || c.StageReaders is not null;
        if (stageShown)
            parts.Add(SummarySentences.LegalStage(EnumCodes.Code(c.LegalStage), c.LegalStageBasis is { } b ? CodeCatalog.Worded(b) : null));
        if (c.StageReaders is { } readers)
        {
            parts.Add(SummarySentences.Readers(Join(readers.Select(r => SummarySentences.ReaderAnswer(r.Item, r.Reader,
                r.Stage is { } s ? EnumCodes.Code(s) : r.Outcome is { } outcome ? CodeCatalog.Worded(outcome) : SummarySentences.NoAnswer,
                r.Quote, r.QuoteInText == true)))));
        }
        // Every reason code, by its catalog name: nothing is left out. A code already named as the stage basis is not repeated.
        var codes = c.ReasonCodes.Where(code => !(stageShown && code == c.LegalStageBasis)).Select(CodeCatalog.Worded).ToList();
        if (c.Status != ConditionStatus.Hit) parts.Add(SummarySentences.ConditionStatus(EnumCodes.Code(c.Status), codes.Count > 0 ? Join(codes) : null));
        else parts.AddRange(codes);
        return EnumCodes.Code(c.Type) + (parts.Count > 0 ? SummarySentences.InBrackets(string.Join(SummarySentences.PartSeparator, parts)) : "");
    }
}
