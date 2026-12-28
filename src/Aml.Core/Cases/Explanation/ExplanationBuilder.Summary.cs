using System.Globalization;
using System.Text;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases.Explanation;

public static partial class ExplanationBuilder
{
    private static string InternalData(ScreenedSubject s, string subject) =>
        SummarySentences.InternalData(subject, SummarySentences.PersonalData(OrMissing(s.DateOfBirth?.ToString()), OrMissing(Join(s.Nationalities)), OrMissing(Gender(s.Gender))),
            s.Identification is null ? SummarySentences.NotProvided : SummarySentences.Provided);

    private static string ExternalData(ComparedAlert c)
    {
        var key = c.Real.Profile.ProfileKey;
        var judged = SummarySentences.Judged(Join(c.Alert.Conditions.Select(Condition)));
        if (key.IsDocumentFirm) return SummarySentences.DocumentFirm(key, Cite(c.Sources)) + JudgedParty(c) + judged + SummarySentences.DocumentFirmLimits(key);
        return key.IsOfDocument ? DocumentPerson(c, judged) : ListProfile(c, judged);
    }

    private static string DocumentPerson(ComparedAlert c, string judged)
    {
        var p = c.Real.Profile;
        return SummarySentences.DocumentPerson(p.ProfileKey, Cite(c.Sources)) + judged
            + SummarySentences.DocumentPersonLimits(p.ProfileKey, c.News is [var first, ..] ? first.UpdatedOn : null, p.Findings.Contains(Finding.ModelRead) ? Findings.ModelRead : null);
    }

    private static string ListProfile(ComparedAlert c, string judged)
    {
        var p = c.Real.Profile;
        return SummarySentences.ListProfile(p.ProfileKey, Join(c.Categories), Cite(c.Sources.Where(x => x.UsedFor == SourceUse.ProfileRecord))) + judged
            + SummarySentences.PersonalData(OrMissing(Join(p.DatesOfBirth.Select(d => d.ToString()))), OrMissing(Join(p.Citizenship)), OrMissing(Gender(p.Gender)))
            + SummarySentences.AttachedNews(c.News.Count > 0 ? Cite(c.Sources.Where(x => x.UsedFor != SourceUse.ProfileRecord)) : null);
    }

    private static string JudgedParty(ComparedAlert c)
    {
        var key = c.Alert.Profile.ProfileKey;
        var judgment = DocumentCandidates.Find(c.Case.Input, key)?.PageJudgment;
        return SummarySentences.JudgedParty(key, OrMissing(judgment?.Category is { } category ? EnumCodes.Code(category) : null), OrMissing(judgment?.Tier is { } tier ? EnumCodes.Code(tier) : null));
    }

    private static readonly (EvidenceGroup Group, string Label)[] NewsStated =
        [.. new[] { EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate, EvidenceGroup.StatedGender }.Select(g => (g, GroupWords(g)))];

    private static string AgreementsAndDifferences(ComparedAlert c)
    {
        var disagreeing = !c.Alert.PairReasonCodes.Contains(AssessmentPolicy.AttachedNewsDisagreesWithProfile) ? "" : Join(NewsStated
            .Where(n => c.Alert.Identity.Evidence.GetValueOrDefault(n.Group)?.DisagreesWithTheProfile() == true)
            .Select(n => n.Label));
        return string.Concat(Remarks(c).Select(SummarySentences.Sentence))
            + SummarySentences.ComparedFields(
                OrMissing(Join(c.Rows.Where(r => r.Status is ComparisonStatus.Exact or ComparisonStatus.Partial).Select(r => r.Field)), SummarySentences.None),
                OrMissing(Join(Conflicting(c)), SummarySentences.None),
                OrMissing(Join(c.Unknown), SummarySentences.None))
            + (disagreeing.Length > 0 ? SummarySentences.SourcesDisagree(disagreeing) : "");
    }

    private static IEnumerable<string> Remarks(ComparedAlert c)
    {
        var (identity, e) = (c.Alert.Identity, c.Alert.Identity.Evidence);
        var name = e.GetValueOrDefault(EvidenceGroup.Name);
        if (ImplausibleAge(e) is { Note: { } hint }) yield return hint;
        if (name is { Note: { } native } && NativeNames.In(name)) yield return SummarySentences.Noted(native, ReasonCodes.NativeNameConflict);
        if (EvidenceBuilder.NotesBirthDiffers(e)) yield return SummarySentences.Noted(e[EvidenceGroup.DateOfBirth].Note, ReasonCodes.NotesBirthDateConflict);
        if (EvidenceBuilder.CalendarYearPattern(e)) yield return SummarySentences.Noted(e[EvidenceGroup.DateOfBirth].Note, ReasonCodes.DobCalendarYearPattern);
        if (identity.RecordsDeathBeforeAccountOpening())
            yield return SummarySentences.Noted(SummarySentences.DeathBeforeAccountOpening(c.Real.Profile.DateOfDeath, c.Real.Subject.AccountOpenedOn), ReasonCodes.DeathBeforeAccountOpening);
        if (identity.IsLeftUndecidedByACommonName() && name?.Note is { } numbers)
            yield return SummarySentences.CommonName(numbers, DirectNameBirthMatch.CommonName);
    }

    private static IEnumerable<string> Conflicting(ComparedAlert c)
    {
        var e = c.Alert.Identity.Evidence;
        if (ImplausibleAge(e) is { } age)
            yield return age.Sources?.Contains(NewsItem.NotesSourceId(c.Alert.Profile.ProfileKey)) == true ? SummarySentences.NotesAge : SummarySentences.NewsDateAge;
        foreach (var row in c.Rows.Where(r => r.Status == ComparisonStatus.Conflict)) yield return row.Field;
        foreach (var (_, label) in NewsStated.Where(n => e.GetValueOrDefault(n.Group)?.Status == ComparisonStatus.Conflict)) yield return label;
        if (EvidenceBuilder.NotesBirthDiffers(e)) yield return SummarySentences.NotesBirthDate;
        if (c.Alert.Identity.RecordsDeathBeforeAccountOpening()) yield return SummarySentences.DeathAndAccountOpening;
    }

    private static Evidence? ImplausibleAge(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        e.GetValueOrDefault(EvidenceGroup.TemporalRole) is { Note: not null } age && age.IsImplausibleAgeAtDocument() ? age : null;

    private static string MatchedBy(IdentityResult identity)
    {
        var e = identity.Evidence;
        var entity = e.GetValueOrDefault(EvidenceGroup.EntityIdentifier);
        return identity.Basis() switch
        {
            IdentityBasis.MatchByWeight => SummarySentences.MatchByWeight(ReasonCodes.FsWeightMatch),
            IdentityBasis.DirectNameBirth => SummarySentences.MatchByNameAndBirth(e.GetValueOrDefault(EvidenceGroup.Name)?.Note),
            IdentityBasis.DirectDocument => SummarySentences.MatchByDocument,
            IdentityBasis.DirectDocumentBirth => SummarySentences.MatchByDocumentAndBirth(e.GetValueOrDefault(EvidenceGroup.Document)?.Note, e.GetValueOrDefault(EvidenceGroup.Name)?.Detail),
            IdentityBasis.DirectEntityIdentifier =>
                (entity?.IsTheSameShip() == true ? SummarySentences.MatchByImoNumber : SummarySentences.MatchByRegistration)
                + (entity?.Note is { } differ ? SummarySentences.InBrackets(differ) : ""),
            var basis => throw new InvalidOperationException($"{basis} is no MATCH rule."),
        };
    }

    private static string Conclusion(AlertResult h) =>
        (h.Identity.Decision == IdentityDecision.Match
            ? MatchedBy(h.Identity)
            : SummarySentences.Decided(IdentityWords(h.Identity.Decision, entity: !h.Profile.IsPersonRecord), EnumCodes.Code(h.Identity.Decision), DecisionBasis(h.Identity)))
        + SummarySentences.PairResult(ResultLabels.Of(h.PairResult, h.Leaning), EnumCodes.Code(h.PairResult))
        + (h.ReviewPriority is { } pr ? SummarySentences.ReviewPriority(CodeCatalog.Worded(pr)) : "")
        + SummarySentences.Reasons(Join(h.Identity.ReasonCodes.Concat(h.PairReasonCodes).Select(CodeCatalog.Worded)))
        + (h.Identity.Decision == IdentityDecision.Match ? SummarySentences.HumansDispose : "")
        + Disposition(h.Disposition);

    private static string DecisionBasis(IdentityResult r)
    {
        if (r.HardConflict is { } hc) return SummarySentences.HardConflictBasis(hc);
        if (r.Basis() == IdentityBasis.NoMatchByWeight) return SummarySentences.WeightBasis(ReasonCodes.FsWeightNoMatch);
        return r.Stage3Row is { } row ? SummarySentences.Stage3Basis(row) : r.ReasonCodes[0];
    }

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
        if (r.MatchWeight is not { } w) return null;
        static string Bits(double x) => x.ToString("0.00", CultureInfo.InvariantCulture);
        string Term(MatchWeightTerm t) => SummarySentences.WeightTerm(EnumCodes.TryParseCode<EvidenceGroup>(t.Level.Split(':')[0], out var g) ? GroupWords(g) : t.Level,
            Bits(t.Weight), t);
        return r.Basis() switch
        {
            IdentityBasis.NoMatchByWeight => SummarySentences.NoMatchByWeight(ReasonCodes.FsWeightNoMatch, Join(w.Terms.Where(t => t.Weight <= weights.InformativeNegativeWeight).Select(Term)))
                + SummarySentences.TotalWeight(Bits(w.Total), weights.NoMatchAtOrBelow is { } low ? SummarySentences.NotAbove(Bits(low)) : "", w.ParameterVersion),
            IdentityBasis.MatchByWeight => SummarySentences.MatchByWeightTerms(ReasonCodes.FsWeightMatch, Join(w.Terms.Where(t => t.Weight > 0).Select(Term)))
                + SummarySentences.TotalWeight(Bits(w.Total), weights.MatchAtOrAbove is { } high ? SummarySentences.NotBelow(Bits(high)) : "", w.ParameterVersion),
            _ => null,
        };
    }

    private static string KeyEvidence(AlertResult h, List<Evidence> support, FellegiSunterParameters weights)
    {
        var sb = new StringBuilder();
        sb.Append(WeightConclusion(h.Identity, weights));
        if (h.Identity.HardConflict is { } hc) sb.Append(SummarySentences.HardConflict(hc, HardConflictConsequence(h.Identity.Basis())));
        sb.Append(support.Count == 0
            ? NoSupport(h.Profile.ProfileKey)
            : SummarySentences.Support(Join(support.Select(v => SummarySentences.SupportItem(GroupWords(v.Group), v, v.Detail is null ? null : CodeCatalog.Worded(v.Detail))))));
        if (h.Identity.LacksDirectIdentifier())
            sb.Append(SummarySentences.NoBilateralDirectIdentifier);
        if (h.PairReasonCodes.Contains(AssessmentPolicy.SubjectKeyDataMissing))
            sb.Append(SummarySentences.KeyDataMissing(CodeCatalog.Worded(AssessmentPolicy.SubjectKeyDataMissing), Join(h.Identity.MissingKeyFields!.Select(GroupWords))));
        return sb.ToString();
    }

    private static string HardConflictConsequence(IdentityBasis basis) => basis switch
    {
        IdentityBasis.HeldByPendingRule => SummarySentences.RuleNotValidated,
        IdentityBasis.HeldForSourceQuality => SummarySentences.SourceQualityHoldsReview,
        _ => SummarySentences.Excludes,
    };

    private static string NoSupport(ProfileKey key) => key.IsDocumentFirm ? SummarySentences.DocumentFirmNoSupport : SummarySentences.NoSupport;

    private static string Disposition(DispositionRecommendation d) =>
        (d.Recommendation is { } r
            ? SummarySentences.Recommended(CodeCatalog.Name(r), EnumCodes.Code(r), Join(d.ReasonCodes.Select(CodeCatalog.Worded)))
            : SummarySentences.NoRecommendation(Join(d.ReasonCodes.Select(CodeCatalog.Worded))))
        + (d.PendingVerifications.Count > 0 ? SummarySentences.PendingVerifications(Join(d.PendingVerifications.Select(CodeCatalog.Worded))) : "");

    private static string Condition(SourceCondition c)
    {
        var parts = new List<string>();
        if (c.RiskCategories.Count > 0) parts.Add(Join(c.RiskCategories));
        var stageShown = c.LegalStage != LegalStage.Unknown || c.StageReaders is not null;
        if (stageShown)
            parts.Add(SummarySentences.LegalStage(EnumCodes.Code(c.LegalStage), c.LegalStageBasis is { } b ? CodeCatalog.Worded(b) : null));
        if (c.StageReaders is { } readers) parts.Add(SummarySentences.Readers(Join(readers.Select(r => SummarySentences.ReaderAnswer(r, Answer(r))))));
        var codes = c.ReasonCodes.Where(code => !(stageShown && code == c.LegalStageBasis)).Select(CodeCatalog.Worded).ToList();
        if (c.Status != ConditionStatus.Hit) parts.Add(SummarySentences.ConditionStatus(EnumCodes.Code(c.Status), codes.Count > 0 ? Join(codes) : null));
        else parts.AddRange(codes);
        return EnumCodes.Code(c.Type) + (parts.Count > 0 ? SummarySentences.InBrackets(string.Join(SummarySentences.PartSeparator, parts)) : "");
    }

    private static string Answer(StageReaderResult read)
    {
        if (read.Stage is { } stage) return EnumCodes.Code(stage);
        return read.Outcome is { } outcome ? CodeCatalog.Worded(outcome) : SummarySentences.NoAnswer;
    }
}
