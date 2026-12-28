using System.Globalization;
using System.Text;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using static Aml.Core.Cases.Explanation.SummarySentences;
using ConditionStatus = Aml.Core.Cases.Conditions.ConditionStatus;
using LegalStage = Aml.Core.PublicTextReading.Stages.LegalStage;

namespace Aml.Core.Cases.Explanation;

internal static class ExplanationSummaries
{
    private static readonly (EvidenceGroup Group, string Label)[] NewsStated =
        [.. new[] { EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate, EvidenceGroup.StatedGender }.Select(g => (g, CodeCatalog.Name(g)))];

    public static string SubjectLabel(ScreenedSubject subject) =>
        $"{(subject.Role == SubjectRole.Customer ? Customer : SummarySentences.RelatedParty(subject.Relationship))} {string.Join(" / ", subject.Names)}";

    public static List<string> Categories(SourceProfile profile) => profile.Categories.Select(c => c.Subcategory is null ? c.Category : $"{c.Category} / {c.Subcategory}").ToList();

    public static List<string> Unknown(IReadOnlyList<ComparisonRow> rows) =>
        rows.Where(r => r.Status is ComparisonStatus.SubjectMissing or ComparisonStatus.ProfileMissing or ComparisonStatus.Uncertain).Select(r => r.Field).ToList();

    public static string InternalData(ScreenedSubject subject) =>
        SummarySentences.InternalData(SubjectLabel(subject), PersonalData(OrMissing(subject.DateOfBirth?.ToString()), OrMissing(Join(subject.Nationalities)), OrMissing(GenderName(subject.Gender))),
            subject.Identification is null ? NotProvided : Provided);

    public static string FirmOnPage(AlertResult alert, PageJudgment? page, IReadOnlyList<ExplanationSource> sources)
    {
        var key = alert.Profile.ProfileKey;
        var category = OrMissing(page?.Category is { } c ? EnumCodes.Code(c) : null);
        var tier = OrMissing(page?.Tier is { } t ? EnumCodes.Code(t) : null);
        return DocumentFirm(key, Cite(sources)) + JudgedParty(key, category, tier) + Judged(Join(alert.Conditions.Select(Condition))) + DocumentFirmLimits(key);
    }

    public static string ExternalData(ScreenedPair kept, AlertResult alert, IReadOnlyList<ExplanationSource> sources)
    {
        var (profile, key, news) = (kept.Profile, kept.Profile.ProfileKey, kept.News);
        var judged = Judged(Join(alert.Conditions.Select(Condition)));
        if (key.IsOfDocument)
            return DocumentPerson(key, Cite(sources)) + judged
                + DocumentPersonLimits(key, news is [var first, ..] ? first.UpdatedOn : null, profile.Findings.Contains(Finding.ModelRead) ? Findings.ModelRead : null);
        return ListProfile(key, Join(Categories(profile)), Cite(sources.Where(x => x.UsedFor == SourceUse.ProfileRecord))) + judged
            + PersonalData(OrMissing(Join(profile.DatesOfBirth.Select(d => d.ToString()))), OrMissing(Join(profile.Citizenship)), OrMissing(GenderName(profile.Gender)))
            + AttachedNews(news.Count > 0 ? Cite(sources.Where(x => x.UsedFor != SourceUse.ProfileRecord)) : null);
    }

    private static string Cite(IEnumerable<ExplanationSource> sources) => string.Concat(sources.Select(x => $"[{x.Ref}]"));

    private static string Condition(SourceCondition condition)
    {
        var parts = new List<string>();
        if (condition.RiskCategories.Count > 0) parts.Add(Join(condition.RiskCategories));
        var stageShown = condition.LegalStage != LegalStage.Unknown || condition.StageReaders is not null;
        if (stageShown)
            parts.Add(SummarySentences.LegalStage(EnumCodes.Code(condition.LegalStage), condition.LegalStageBasis is { } b ? CodeCatalog.Worded(b) : null));
        if (condition.StageReaders is { } readers) parts.Add(Readers(Join(readers.Select(r => ReaderAnswer(r, Answer(r))))));
        var codes = condition.ReasonCodes.Where(code => !(stageShown && code == condition.LegalStageBasis)).Select(CodeCatalog.Worded).ToList();
        if (condition.Status != ConditionStatus.Hit) parts.Add(SummarySentences.ConditionStatus(EnumCodes.Code(condition.Status), codes.Count > 0 ? Join(codes) : null));
        else parts.AddRange(codes);
        return EnumCodes.Code(condition.Type) + (parts.Count > 0 ? InBrackets(JoinParts(parts)) : "");
    }

    private static string Answer(StageReaderResult read)
    {
        if (read.Stage is { } stage) return EnumCodes.Code(stage);
        return read.Outcome is { } outcome ? CodeCatalog.Worded(outcome) : NoAnswer;
    }

    public static string AgreementsAndDifferences(AlertResult alert, IReadOnlyList<ComparisonRow> rows)
    {
        var disagreeing = !alert.PairReasonCodes.Contains(AssessmentPolicy.AttachedNewsDisagreesWithProfile) ? "" : Join(NewsStated
            .Where(n => alert.Identity.Evidence.GetValueOrDefault(n.Group)?.DisagreesWithTheProfile() == true)
            .Select(n => n.Label));
        return ComparedFields(
                OrMissing(Join(rows.Where(r => r.Status is ComparisonStatus.Exact or ComparisonStatus.Partial).Select(r => r.Field)), None),
                OrMissing(Join(Conflicting(alert, rows)), None),
                OrMissing(Join(Unknown(rows)), None))
            + (disagreeing.Length > 0 ? SummarySentences.SourcesDisagree(disagreeing) : "");
    }

    public static IEnumerable<string> Remarks(ScreenedPair kept, IdentityResult identity)
    {
        var evidence = identity.Evidence;
        var (name, birth) = (evidence.GetValueOrDefault(EvidenceGroup.Name), evidence.GetValueOrDefault(EvidenceGroup.DateOfBirth));
        if (ImplausibleAge(evidence) is { Note: { } hint }) yield return hint;
        if (name is { Note: { } native } && NativeNames.In(name)) yield return SummarySentences.Noted(native, ReasonCodes.NativeNameConflict);
        if (birth.DiffersFromTheNotes()) yield return SummarySentences.Noted(birth.Note, ReasonCodes.NotesBirthDateConflict);
        if (birth.IsAYearConversionApart()) yield return SummarySentences.Noted(birth.Note, ReasonCodes.DobCalendarYearPattern);
        if (identity.RecordsDeathBeforeAccountOpening())
            yield return SummarySentences.Noted(SummarySentences.DeathBeforeAccountOpening(kept.Profile.DateOfDeath, kept.Subject.AccountOpenedOn), ReasonCodes.DeathBeforeAccountOpening);
        if (identity.IsLeftUndecidedByACommonName() && name?.Note is { } numbers)
            yield return SummarySentences.CommonName(numbers);
    }

    private static IEnumerable<string> Conflicting(AlertResult alert, IReadOnlyList<ComparisonRow> rows)
    {
        var evidence = alert.Identity.Evidence;
        if (ImplausibleAge(evidence) is { } age)
            yield return age.Sources?.Contains(NewsItem.NotesSourceId(alert.Profile.ProfileKey)) == true ? SummarySentences.NotesAge : SummarySentences.NewsDateAge;
        foreach (var row in rows.Where(r => r.Status == ComparisonStatus.Conflict)) yield return row.Field;
        foreach (var (_, label) in NewsStated.Where(n => evidence.GetValueOrDefault(n.Group)?.Status == ComparisonStatus.Conflict)) yield return label;
        if (evidence.GetValueOrDefault(EvidenceGroup.DateOfBirth).DiffersFromTheNotes()) yield return SummarySentences.NotesBirthDate;
        if (alert.Identity.RecordsDeathBeforeAccountOpening()) yield return SummarySentences.DeathAndAccountOpening;
    }

    private static Evidence? ImplausibleAge(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence) =>
        evidence.GetValueOrDefault(EvidenceGroup.TemporalRole) is { Note: not null } age && age.IsImplausibleAgeAtDocument() ? age : null;

    public static string DecidedIdentity(AlertResult alert)
    {
        var identity = alert.Identity;
        if (identity.Decision != IdentityDecision.Match) return SummarySentences.Decided(identity, entity: !alert.Profile.IsPersonRecord, DecisionBasis(identity));
        var evidence = identity.Evidence;
        var entity = evidence.GetValueOrDefault(EvidenceGroup.EntityIdentifier);
        return identity.Basis() switch
        {
            IdentityBasis.MatchByWeight => SummarySentences.MatchByWeight,
            IdentityBasis.DirectNameBirth => SummarySentences.MatchByNameAndBirth(evidence.GetValueOrDefault(EvidenceGroup.Name)?.Note),
            IdentityBasis.DirectDocument => SummarySentences.MatchByDocument,
            IdentityBasis.DirectDocumentBirth => SummarySentences.MatchByDocumentAndBirth(evidence.GetValueOrDefault(EvidenceGroup.Document)?.Note, evidence.GetValueOrDefault(EvidenceGroup.Name)?.Detail),
            IdentityBasis.DirectEntityIdentifier =>
                (entity?.IsTheSameShip() == true ? SummarySentences.MatchByImoNumber : SummarySentences.MatchByRegistration)
                + (entity?.Note is { } differ ? SummarySentences.InBrackets(differ) : ""),
            var basis => throw new InvalidOperationException($"{basis} is no MATCH rule."),
        };
    }

    public static string Conclusion(AlertResult alert) =>
        SummarySentences.PairResult(ResultLabels.Of(alert.PairResult, alert.Leaning), EnumCodes.Code(alert.PairResult))
        + (alert.ReviewPriority is { } pr ? SummarySentences.ReviewPriority(CodeCatalog.Worded(pr)) : "")
        + SummarySentences.Reasons(Join(alert.Identity.ReasonCodes.Concat(alert.PairReasonCodes).Select(CodeCatalog.Worded)))
        + (alert.Identity.Decision == IdentityDecision.Match ? SummarySentences.HumansDispose : "");

    public static string? WeightConclusion(IdentityResult identity, FellegiSunterParameters weights)
    {
        if (identity.MatchWeight is not { } weight) return null;
        static string Bits(double x) => x.ToString("0.00", CultureInfo.InvariantCulture);
        string Term(MatchWeightTerm t) => SummarySentences.WeightTerm(EnumCodes.TryParseCode<EvidenceGroup>(t.Level.Split(':')[0], out var group) ? CodeCatalog.Name(group) : t.Level,
            Bits(t.Weight), t);
        return identity.Basis() switch
        {
            IdentityBasis.NoMatchByWeight => SummarySentences.NoMatchByWeight(Join(weight.Terms.Where(t => t.Weight <= weights.InformativeNegativeWeight).Select(Term)))
                + SummarySentences.TotalWeight(Bits(weight.Total), weights.NoMatchAtOrBelow is { } low ? SummarySentences.NotAbove(Bits(low)) : "", weight.ParameterVersion),
            IdentityBasis.MatchByWeight => SummarySentences.MatchByWeightTerms(Join(weight.Terms.Where(t => t.Weight > 0).Select(Term)))
                + SummarySentences.TotalWeight(Bits(weight.Total), weights.MatchAtOrAbove is { } high ? SummarySentences.NotBelow(Bits(high)) : "", weight.ParameterVersion),
            _ => null,
        };
    }

    public static string KeyEvidence(AlertResult alert)
    {
        var support = alert.Identity.Evidence.Values.Where(e => e.IsSupport).ToList();
        var sb = new StringBuilder();
        if (alert.Identity.HardConflict is { } hc) sb.Append(SummarySentences.HardConflict(hc, alert.Identity.Basis()));
        sb.Append(support.Count == 0
            ? SummarySentences.NoSupport(alert.Profile.ProfileKey)
            : SummarySentences.Support(Join(support.Select(e => SupportItem(CodeCatalog.Name(e.Group), e, e.Detail is null ? null : CodeCatalog.Worded(e.Detail))))));
        if (alert.Identity.LacksDirectIdentifier())
            sb.Append(SummarySentences.NoBilateralDirectIdentifier);
        if (alert.PairReasonCodes.Contains(AssessmentPolicy.SubjectKeyDataMissing))
            sb.Append(SummarySentences.KeyDataMissing(CodeCatalog.Worded(AssessmentPolicy.SubjectKeyDataMissing), Join(alert.Identity.MissingKeyFields!.Select(CodeCatalog.Name))));
        return sb.ToString();
    }

    public static string Disposition(DispositionRecommendation disposition) =>
        (disposition.Recommendation is { } r
            ? SummarySentences.Recommended(CodeCatalog.Name(r), EnumCodes.Code(r), Join(disposition.ReasonCodes.Select(CodeCatalog.Worded)))
            : SummarySentences.NoRecommendation(Join(disposition.ReasonCodes.Select(CodeCatalog.Worded))))
        + (disposition.PendingVerifications.Count > 0 ? SummarySentences.PendingVerifications(Join(disposition.PendingVerifications.Select(CodeCatalog.Worded))) : "");
}
