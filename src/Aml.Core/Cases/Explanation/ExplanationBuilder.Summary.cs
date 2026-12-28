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
        SummarySentences.InternalData(subject, SummarySentences.PersonalData(OrMissing(s.DateOfBirth?.ToString()), OrMissing(Join(s.Nationalities)), OrMissing(Gender(s.Gender))),
            s.Document is null ? SummarySentences.NotProvided : SummarySentences.Provided);

    private static string ExternalData(ComparedHit c)
    {
        var p = c.Real.Profile;
        var judged = SummarySentences.Judged(Join(c.Hit.Conditions.Select(Condition)));
        return p.ProfileKey.IsDocumentFirm ? SummarySentences.DocumentFirm(p.ProfileKey, Cite(c.Sources)) + JudgedParty(c) + judged + SummarySentences.DocumentFirmLimits(p.ProfileKey)
            : p.ProfileKey.IsOfDocument
            ? SummarySentences.DocumentPerson(p.ProfileKey, Cite(c.Sources)) + judged
                + SummarySentences.DocumentPersonLimits(p.ProfileKey, c.News is [var first, ..] ? first.UpdatedOn : null, p.Findings.Contains(Findings.ModelRead) ? Findings.ModelRead : null)
            : SummarySentences.ListProfile(p.ProfileKey, Join(c.Categories), Cite(c.Sources.Where(x => x.UsedFor == SourceUse.ProfileRecord))) + judged
                + SummarySentences.PersonalData(OrMissing(Join(p.DatesOfBirth.Select(d => d.ToString()))), OrMissing(Join(p.Citizenship)), OrMissing(Gender(p.Gender)))
                + SummarySentences.AttachedNews(c.News.Count > 0 ? Cite(c.Sources.Where(x => x.UsedFor != SourceUse.ProfileRecord)) : null);
    }

    private static string JudgedParty(ComparedHit c)
    {
        var key = c.Hit.Profile.ProfileKey;
        var judgment = DocumentCandidates.Find(c.Case.Input, key)?.PageJudgment;
        return SummarySentences.JudgedParty(key, OrMissing(judgment?.Category is { } category ? EnumCodes.Code(category) : null), OrMissing(judgment?.Tier is { } tier ? EnumCodes.Code(tier) : null));
    }

    private static readonly (EvidenceGroup Group, string Label)[] NewsStated =
        [.. new[] { EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate, EvidenceGroup.StatedGender }.Select(g => (g, GroupWords(g)))];

    private static string AgreementsAndDifferences(ComparedHit c)
    {
        var disagreeing = !c.Hit.PairReasonCodes.Contains(AssessmentPolicy.AttachedNewsDisagreesWithProfile) ? "" : Join(NewsStated
            .Where(n => c.Hit.Identity.Evidence.GetValueOrDefault(n.Group) is { Status: ComparisonStatus.Uncertain, Detail: ReasonCodes.NewsBirthDateDifference or ReasonCodes.NewsGenderDifference })
            .Select(n => n.Label));
        return string.Concat(Remarks(c).Select(SummarySentences.Sentence))
            + SummarySentences.ComparedFields(
                OrMissing(Join(c.Rows.Where(r => r.Status is ComparisonStatus.Exact or ComparisonStatus.Partial).Select(r => r.Field)), SummarySentences.None),
                OrMissing(Join(Conflicting(c)), SummarySentences.None),
                OrMissing(Join(c.Unknown), SummarySentences.None))
            + (disagreeing.Length > 0 ? SummarySentences.SourcesDisagree(disagreeing) : "");
    }

    private static IEnumerable<string> Remarks(ComparedHit c)
    {
        var (identity, e) = (c.Hit.Identity, c.Hit.Identity.Evidence);
        var name = e.GetValueOrDefault(EvidenceGroup.Name);
        if (ImplausibleAge(e) is { Note: { } hint }) yield return hint;
        if (name is { Note: { } native } && NativeNames.In(name)) yield return SummarySentences.Noted(native, ReasonCodes.NativeNameConflict);
        if (EvidenceBuilder.NotesBirthDiffers(e)) yield return SummarySentences.Noted(e[EvidenceGroup.DateOfBirth].Note, ReasonCodes.NotesBirthDateConflict);
        if (EvidenceBuilder.CalendarYearPattern(e)) yield return SummarySentences.Noted(e[EvidenceGroup.DateOfBirth].Note, ReasonCodes.DobCalendarYearPattern);
        if (identity.ReasonCodes.Contains(ReasonCodes.DeathBeforeAccountOpening))
            yield return SummarySentences.Noted(SummarySentences.DeathBeforeAccountOpening(c.Real.Profile.DateOfDeath, c.Real.Subject.AccountOpenedOn), ReasonCodes.DeathBeforeAccountOpening);
        if (identity.ReasonCodes.Contains(DirectNameBirthMatch.CommonName) && name?.Note is { } numbers)
            yield return SummarySentences.CommonName(numbers, DirectNameBirthMatch.CommonName);
    }

    private static IEnumerable<string> Conflicting(ComparedHit c)
    {
        var e = c.Hit.Identity.Evidence;
        if (ImplausibleAge(e) is { } age)
            yield return age.Sources?.Contains(NewsItem.NotesSourceId(c.Hit.Profile.ProfileKey)) == true ? SummarySentences.NotesAge : SummarySentences.NewsDateAge;
        foreach (var row in c.Rows.Where(r => r.Status == ComparisonStatus.Conflict)) yield return row.Field;
        foreach (var (_, label) in NewsStated.Where(n => e.GetValueOrDefault(n.Group)?.Status == ComparisonStatus.Conflict)) yield return label;
        if (EvidenceBuilder.NotesBirthDiffers(e)) yield return SummarySentences.NotesBirthDate;
        if (c.Hit.Identity.ReasonCodes.Contains(ReasonCodes.DeathBeforeAccountOpening)) yield return SummarySentences.DeathAndAccountOpening;
    }

    private static Evidence? ImplausibleAge(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        e.GetValueOrDefault(EvidenceGroup.TemporalRole) is { Detail: ReasonCodes.AgeImplausibleAtDocument, Note: not null } age ? age : null;

    private static string MatchedBy(IdentityResult identity)
    {
        var e = identity.Evidence;
        var entity = e.GetValueOrDefault(EvidenceGroup.EntityIdentifier);
        return (identity.ReasonCodes is [var first, ..] ? first : null) switch
        {
            ReasonCodes.FsWeightMatch => SummarySentences.MatchByWeight(ReasonCodes.FsWeightMatch),
            DirectNameBirthMatch.Reason => SummarySentences.MatchByNameAndBirth(e.GetValueOrDefault(EvidenceGroup.Name)?.Note),
            DirectDocumentMatch.Reason => SummarySentences.MatchByDocument,
            DirectDocumentBirthMatch.Reason => SummarySentences.MatchByDocumentAndBirth(e.GetValueOrDefault(EvidenceGroup.Document)?.Note, e.GetValueOrDefault(EvidenceGroup.Name)?.Detail),
            ReasonCodes.DirectEntityIdentifierMatch =>
                (entity?.Detail == EvidenceDetails.SameImoNumber ? SummarySentences.MatchByImoNumber : SummarySentences.MatchByRegistration)
                + (entity?.Note is { } differ ? SummarySentences.InBrackets(differ) : ""),
            var code => throw new InvalidOperationException($"No MATCH rule is named {code}."),
        };
    }

    private static string Conclusion(HitResult h) =>
        (h.Identity.Decision == IdentityDecision.Match
            ? MatchedBy(h.Identity)
            : SummarySentences.Decided(IdentityWords(h.Identity.Decision, entity: !h.Profile.IsPersonRecord), EnumCodes.Code(h.Identity.Decision),
                h.Identity.HardConflict is { } hc ? SummarySentences.HardConflictBasis(hc)
                    : h.Identity.ReasonCodes is [ReasonCodes.FsWeightNoMatch, ..] ? SummarySentences.WeightBasis(ReasonCodes.FsWeightNoMatch)
                    : h.Identity.Stage3Row is { } row ? SummarySentences.Stage3Basis(row) : h.Identity.ReasonCodes[0]))
        + SummarySentences.PairResult(ResultLabels.Of(h.PairResult, h.Leaning), EnumCodes.Code(h.PairResult))
        + (h.ReviewPriority is { } pr ? SummarySentences.ReviewPriority(CodeCatalog.Worded(pr)) : "")
        + SummarySentences.Reasons(Join(h.Identity.ReasonCodes.Concat(h.PairReasonCodes).Select(CodeCatalog.Worded)))
        + (h.Identity.Decision == IdentityDecision.Match ? SummarySentences.HumansDispose : "")
        + Disposition(h.Disposition);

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

    private static string? WeightConclusion(IdentityResult r, FellegiSunterParameters weights)
    {
        if (r.MatchWeight is not { } w || r.ReasonCodes.Count == 0) return null;
        static string Bits(double x) => x.ToString("0.00", CultureInfo.InvariantCulture);
        string Term(MatchWeightTerm t) => SummarySentences.WeightTerm(EnumCodes.TryParseCode<EvidenceGroup>(t.Level.Split(':')[0], out var g) ? GroupWords(g) : t.Level,
            Bits(t.Weight), t);
        return r.ReasonCodes[0] switch
        {
            ReasonCodes.FsWeightNoMatch => SummarySentences.NoMatchByWeight(ReasonCodes.FsWeightNoMatch, Join(w.Terms.Where(t => t.Weight <= weights.InformativeNegativeWeight).Select(Term)))
                + SummarySentences.TotalWeight(Bits(w.Total), weights.NoMatchAtOrBelow is { } low ? SummarySentences.NotAbove(Bits(low)) : "", w.ParameterVersion),
            ReasonCodes.FsWeightMatch => SummarySentences.MatchByWeightTerms(ReasonCodes.FsWeightMatch, Join(w.Terms.Where(t => t.Weight > 0).Select(Term)))
                + SummarySentences.TotalWeight(Bits(w.Total), weights.MatchAtOrAbove is { } high ? SummarySentences.NotBelow(Bits(high)) : "", w.ParameterVersion),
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
            ? h.Profile.ProfileKey.IsDocumentFirm ? SummarySentences.DocumentFirmNoSupport : SummarySentences.NoSupport
            : SummarySentences.Support(Join(support.Select(v => SummarySentences.SupportItem(GroupWords(v.Group), v, v.Detail is null ? null : CodeCatalog.Worded(v.Detail))))));
        if (h.Identity.ReasonCodes.Contains(ReasonCodes.NoBilateralDirectIdentifier))
            sb.Append(SummarySentences.NoBilateralDirectIdentifier);
        if (h.PairReasonCodes.Contains(AssessmentPolicy.SubjectKeyDataMissing))
            sb.Append(SummarySentences.KeyDataMissing(CodeCatalog.Worded(AssessmentPolicy.SubjectKeyDataMissing), Join(h.Identity.MissingKeyFields!.Select(GroupWords))));
        return sb.ToString();
    }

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
            parts.Add(SummarySentences.Readers(Join(readers.Select(r => SummarySentences.ReaderAnswer(r,
                r.Stage is { } s ? EnumCodes.Code(s) : r.Outcome is { } outcome ? CodeCatalog.Worded(outcome) : SummarySentences.NoAnswer)))));
        }
        var codes = c.ReasonCodes.Where(code => !(stageShown && code == c.LegalStageBasis)).Select(CodeCatalog.Worded).ToList();
        if (c.Status != ConditionStatus.Hit) parts.Add(SummarySentences.ConditionStatus(EnumCodes.Code(c.Status), codes.Count > 0 ? Join(codes) : null));
        else parts.AddRange(codes);
        return EnumCodes.Code(c.Type) + (parts.Count > 0 ? SummarySentences.InBrackets(string.Join(SummarySentences.PartSeparator, parts)) : "");
    }
}
