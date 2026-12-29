using System.Globalization;
using System.Text;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using static Aml.Core.Cases.Explanation.SummarySentences;
using static Aml.Core.SharedKernel.Phrasing;
using ConditionStatus = Aml.Core.Cases.Conditions.ConditionStatus;
using LegalStage = Aml.Core.PublicTextReading.Stages.LegalStage;

namespace Aml.Core.Cases.Explanation;

internal sealed class ExplainedPair
{
    private static readonly (EvidenceGroup Group, string Label)[] NewsStated =
        [.. new[] { EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate, EvidenceGroup.StatedGender }.Select(g => (g, CodeCatalog.Table.Name(g)))];

    private readonly AnalysedCase _analysed;
    private readonly Alert _alert;
    private readonly SourceProfile _profile;
    private readonly ScreenedPair _kept;
    private readonly IdentityResult _identity;
    private readonly IReadOnlyDictionary<EvidenceGroup, Evidence> _evidence;

    public ExplainedPair(AnalysedCase analysed, Alert alert)
    {
        (_analysed, _alert, _identity, _evidence) = (analysed, alert, alert.Identity, alert.Identity.Evidence);
        News = analysed.Input.NewsOf(alert.Profile.ProfileKey);
        Supplied = new(analysed.Input.Subject, alert.Profile, analysed.Input.EvidenceNewsOf(alert.Profile.ProfileKey), analysed.AsOf);
        _kept = RealDates.Keep(Supplied).Kept;
        _profile = _kept.Profile;
        Comparison = new(_kept, _evidence);
        Sources = [.. ProfileSources(), .. NewsSources(), .. NotesSource()];
    }

    public IReadOnlyList<NewsItem> News { get; }

    public ScreenedPair Supplied { get; }

    public PairComparison Comparison { get; }

    public IReadOnlyList<ExplanationSource> Sources { get; }

    public ModelStanding? NewsModelStanding =>
        _profile.Findings.Contains(Finding.ModelRead) ? _analysed.NewsModel.StandingOf(_analysed.Input.DocumentOf(_profile.ProfileKey)?.Model?.Version) : null;

    public string SubjectLabel =>
        $"{(_kept.Subject.Role == SubjectRole.Customer ? Customer : SummarySentences.RelatedParty(_kept.Subject.Relationship))} {string.Join(" / ", _kept.Subject.Names)}";

    public IReadOnlyList<string> Categories => [.. _profile.Categories.Select(c => c.Subcategory is null ? c.Category : $"{c.Category} / {c.Subcategory}")];

    public IReadOnlyList<string> DataQualityFindings() =>
        [.. _kept.Subject.Findings.Select(f => f.ToString()).Concat(_kept.Subject.Addresses.Select(a => a.Detail).OfType<string>())
            .Concat(_profile.Findings.Select(f => f.ToString())).Concat(_identity.Findings ?? []).Distinct()];

    public ExplanationSummary Summary() =>
        new(ScreenedSubjectData(), _profile.ProfileKey.IsDocumentFirm ? FirmOnPage() : ProfileData(), string.Concat(Remarks().Select(Sentence)) + AgreementsAndDifferences(),
            WeightConclusion() + KeyEvidence(), DecidedIdentity() + Conclusion() + Disposition());

    private IEnumerable<ExplanationSource> ProfileSources() =>
        _profile.Sources.Select((s, i) => new ExplanationSource($"S{i + 1}", s.Id, s.Name, s.Url, s.PublishedOn, s.RetrievedOn, SourceUse.ProfileRecord, true));

    private IEnumerable<ExplanationSource> NewsSources()
    {
        var use = _alert.Conditions.Any(c => c.Type == ListType.AdverseMedia) ? SourceUse.LegalStage : SourceUse.Context;
        return News.Select((n, i) => new ExplanationSource(CaseNews.SourceRef(_profile, i), n.SourceId(_profile.ProfileKey, i), NewsSource(n.Publisher, n.Title),
            n.Url, n.PublishedOn?.ToString(), n.RetrievedOn, i < Supplied.News.Count ? use : SourceUse.Context, true, n.Publisher));
    }

    private IEnumerable<ExplanationSource> NotesSource() =>
        _profile.Notes is null ? [] : [new(CaseNews.SourceRef(_profile, News.Count), NewsItem.NotesSourceId(_profile.ProfileKey), SummarySentences.ProfileNotes, null, null, null, SourceUse.ProfileRecord, true)];

    private string ScreenedSubjectData()
    {
        var subject = _kept.Subject;
        return SummarySentences.ScreenedSubjectData(SubjectLabel, PersonalData(OrMissing(subject.DateOfBirth?.ToString()), OrMissing(Join(subject.Nationalities)), OrMissing(GenderName(subject.Gender))),
            subject.Identification is null ? NotProvided : Provided);
    }

    private string FirmOnPage()
    {
        var page = _analysed.Input.DocumentOf(_profile.ProfileKey)?.PageAssessment;
        var category = OrMissing(page?.Category is { } c ? EnumCodes.Code(c) : null);
        var tier = OrMissing(page?.Tier is { } t ? EnumCodes.Code(t) : null);
        return DocumentFirm(_profile.ProfileKey, Cite(Sources)) + AssessedParty(_profile.ProfileKey, category, tier) + JudgedConditions() + DocumentFirmLimits(_profile.ProfileKey);
    }

    private string ProfileData()
    {
        var (key, news) = (_profile.ProfileKey, _kept.News);
        if (key.IsOfDocument)
            return DocumentPerson(key, Cite(Sources)) + JudgedConditions()
                + DocumentPersonLimits(key, news is [var first, ..] ? first.UpdatedOn : null, NewsModelStanding);
        return ListProfile(key, Join(Categories), Cite(Sources.Where(x => x.UsedFor == SourceUse.ProfileRecord))) + JudgedConditions()
            + PersonalData(OrMissing(Join(_profile.DatesOfBirth.Select(d => d.ToString()))), OrMissing(Join(_profile.Citizenship)), OrMissing(GenderName(_profile.Gender)))
            + AttachedNews(News.Count > 0 ? Cite(Sources.Where(x => x.UsedFor != SourceUse.ProfileRecord)) : null);
    }

    private static string Cite(IEnumerable<ExplanationSource> sources) => string.Concat(sources.Select(x => $"[{x.Ref}]"));

    private string JudgedConditions() => Judged(Join(_alert.Conditions.Select(Condition)));

    private static string Condition(SourceCondition condition)
    {
        var parts = new List<string>();
        if (condition.RiskCategories.Count > 0) parts.Add(Join(condition.RiskCategories));
        var stageShown = condition.LegalStage != LegalStage.Unknown || condition.StageReaders is not null;
        if (stageShown)
            parts.Add(SummarySentences.LegalStage(EnumCodes.Code(condition.LegalStage), condition.LegalStageBasis is { } b ? CodeCatalog.Table.Worded(b) : null));
        if (condition.StageReaders is { } readers) parts.Add(Readers(Join(readers.Select(r => ReaderAnswer(r, Answer(r))))));
        var codes = condition.ReasonCodes.Where(code => !(stageShown && code == condition.LegalStageBasis)).Select(CodeCatalog.Table.Worded).ToList();
        if (condition.Status != ConditionStatus.Hit) parts.Add(SummarySentences.ConditionStatus(EnumCodes.Code(condition.Status), codes.Count > 0 ? Join(codes) : null));
        else parts.AddRange(codes);
        return EnumCodes.Code(condition.Type) + (parts.Count > 0 ? InBrackets(JoinParts(parts)) : "");
    }

    private static string Answer(StageReaderResult read)
    {
        if (read.Stage is { } stage) return EnumCodes.Code(stage);
        return read.Outcome is { } outcome ? CodeCatalog.Table.Worded(outcome) : NoAnswer;
    }

    private string AgreementsAndDifferences()
    {
        var disagreeing = !_alert.PairReasonCodes.Contains(AssessmentPolicy.AttachedNewsDisagreesWithProfile) ? "" : Join(NewsStated
            .Where(n => _evidence.GetValueOrDefault(n.Group)?.DisagreesWithTheProfile() == true)
            .Select(n => n.Label));
        return ComparedFields(OrMissing(Join(Comparison.Agreeing()), None), OrMissing(Join(Conflicting()), None), OrMissing(Join(Comparison.Unknown()), None))
            + (disagreeing.Length > 0 ? SourcesDisagree(disagreeing) : "");
    }

    private IEnumerable<string> Remarks()
    {
        var (name, birth) = (_evidence.GetValueOrDefault(EvidenceGroup.Name), _evidence.GetValueOrDefault(EvidenceGroup.DateOfBirth));
        if (ImplausibleAge() is { Note: { } hint }) yield return hint;
        if (name is { Note: { } native } && NativeNames.In(name)) yield return Noted(native, ReasonCodes.NativeNameConflict);
        if (birth.DiffersFromTheNotes()) yield return Noted(birth.Note, ReasonCodes.NotesBirthDateConflict);
        if (birth.IsAYearConversionApart()) yield return Noted(birth.Note, ReasonCodes.DobCalendarYearPattern);
        if (_identity.RecordsDeathBeforeAccountOpening())
            yield return Noted(DeathBeforeAccountOpening(_profile.DateOfDeath, _kept.Subject.AccountOpenedOn), ReasonCodes.DeathBeforeAccountOpening);
        if (_identity.IsLeftUndecidedByACommonName() && name?.Note is { } numbers)
            yield return CommonName(numbers);
    }

    private IEnumerable<string> Conflicting()
    {
        if (ImplausibleAge() is { } age) yield return age.Sources?.Contains(NewsItem.NotesSourceId(_profile.ProfileKey)) == true ? NotesAge : NewsDateAge;
        foreach (var field in Comparison.Conflicting()) yield return field;
        foreach (var (_, label) in NewsStated.Where(n => _evidence.GetValueOrDefault(n.Group)?.Status == ComparisonStatus.Conflict)) yield return label;
        if (_evidence.GetValueOrDefault(EvidenceGroup.DateOfBirth).DiffersFromTheNotes()) yield return NotesBirthDate;
        if (_identity.RecordsDeathBeforeAccountOpening()) yield return DeathAndAccountOpening;
    }

    private Evidence? ImplausibleAge() => _evidence.GetValueOrDefault(EvidenceGroup.TemporalRole) is { Note: not null } age && age.IsImplausibleAgeAtDocument() ? age : null;

    private string DecidedIdentity()
    {
        if (_identity.Decision != IdentityDecision.Match) return Decided(_identity, entity: !_profile.IsPersonRecord, DecisionBasis(_identity));
        var entity = _evidence.GetValueOrDefault(EvidenceGroup.EntityIdentifier);
        return _identity.Basis() switch
        {
            IdentityBasis.MatchByWeight => SummarySentences.MatchByWeight,
            IdentityBasis.DirectNameBirth => MatchByNameAndBirth(_evidence.GetValueOrDefault(EvidenceGroup.Name)?.Note),
            IdentityBasis.DirectDocument => MatchByDocument,
            IdentityBasis.DirectDocumentBirth => MatchByDocumentAndBirth(_evidence.GetValueOrDefault(EvidenceGroup.IdentityDocument)?.Note, _evidence.GetValueOrDefault(EvidenceGroup.Name)?.Detail),
            IdentityBasis.DirectEntityIdentifier =>
                (entity?.IsTheSameShip() == true ? MatchByImoNumber : MatchByRegistration) + (entity?.Note is { } differ ? InBrackets(differ) : ""),
            var basis => throw new InvalidOperationException($"{basis} is no MATCH rule."),
        };
    }

    private string Conclusion() =>
        PairResult(ResultLabels.Of(_alert.PairResult, _alert.Leaning), EnumCodes.Code(_alert.PairResult))
        + (_alert.ReviewPriority is { } pr ? SummarySentences.ReviewPriority(CodeCatalog.Table.Worded(pr)) : "")
        + Reasons(Join(_identity.ReasonCodes.Concat(_alert.PairReasonCodes).Select(CodeCatalog.Table.Worded)))
        + (_identity.Decision == IdentityDecision.Match ? HumansDispose : "");

    private string? WeightConclusion()
    {
        if (_identity.MatchWeight is not { } weight) return null;
        var weights = _analysed.Rules.MatchWeight;
        static string Bits(double x) => x.ToString("0.00", CultureInfo.InvariantCulture);
        string Terms(Func<MatchWeightTerm, bool> counted) => Join(weight.Terms.Where(counted)
            .Select(t => WeightTerm(EnumCodes.TryParseCode<EvidenceGroup>(t.Level.Split(':')[0], out var group) ? CodeCatalog.Table.Name(group) : t.Level, Bits(t.Weight), t)));
        return _identity.Basis() switch
        {
            IdentityBasis.NoMatchByWeight => SummarySentences.NoMatchByWeight(Terms(t => t.Weight <= weights.InformativeNegativeWeight))
                + TotalWeight(Bits(weight.Total), weights.NoMatchAtOrBelow is { } low ? NotAbove(Bits(low)) : "", weight.ParameterVersion),
            IdentityBasis.MatchByWeight => MatchByWeightTerms(Terms(t => t.Weight > 0))
                + TotalWeight(Bits(weight.Total), weights.MatchAtOrAbove is { } high ? NotBelow(Bits(high)) : "", weight.ParameterVersion),
            _ => null,
        };
    }

    private string KeyEvidence()
    {
        var support = _identity.Evidence.Values.Where(e => e.IsSupport).ToList();
        var sb = new StringBuilder();
        if (_identity.HardConflict is { } hc) sb.Append(HardConflict(hc, _identity.Basis()));
        sb.Append(support.Count == 0
            ? NoSupport(_profile.ProfileKey)
            : Support(Join(support.Select(e => SupportItem(CodeCatalog.Table.Name(e.Group), e, e.Detail is null ? null : CodeCatalog.Table.Worded(e.Detail))))));
        if (_identity.LacksDirectIdentifier()) sb.Append(NoBilateralDirectIdentifier);
        if (_alert.PairReasonCodes.Contains(AssessmentPolicy.SubjectKeyDataMissing))
            sb.Append(KeyDataMissing(CodeCatalog.Table.Worded(AssessmentPolicy.SubjectKeyDataMissing), Join(_identity.MissingKeyFields!.Select(CodeCatalog.Table.Name))));
        return sb.ToString();
    }

    private string Disposition()
    {
        var (recommendation, reasons, pending) = _alert.Disposition;
        return (recommendation is { } r ? Recommended(CodeCatalog.Table.Name(r), EnumCodes.Code(r), Join(reasons.Select(CodeCatalog.Table.Worded))) : NoRecommendation(Join(reasons.Select(CodeCatalog.Table.Worded))))
            + (pending.Count > 0 ? PendingVerifications(Join(pending.Select(CodeCatalog.Table.Worded))) : "");
    }
}
