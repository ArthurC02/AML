using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using static Aml.Core.Cases.Report.CandidateWords;
using static Aml.Core.Cases.Explanation.SummarySentences;
using ConditionStatus = Aml.Core.Cases.Conditions.ConditionStatus;

namespace Aml.Core.Cases.Report;

internal sealed class JudgedCandidate
{
    private readonly AlertExplanation _explained;
    private readonly IReadOnlyList<EvidenceGroup> _missingOfCustomer;
    private readonly SourceProfile _profile;
    private readonly bool _isEntity;

    public JudgedCandidate(AlertExplanation explained, CaseAnalysis analysis)
    {
        var alert = analysis.Alerts[explained.AlertNumber - 1];
        (_explained, _missingOfCustomer, _isEntity) = (explained, alert.Identity.MissingKeyFields ?? [], !alert.Profile.IsPersonRecord);
        _profile = alert.Profile;
        LeavesNothingToReview = alert.LeavesNothingToReview();
        Fields = [.. explained.Comparison.Select((row, i) => new ComparedField(row, CandidateWords.Fields[i], Side) { OfAnEntity = _isEntity })];
    }

    public IReadOnlyList<ComparedField> Fields { get; }

    public bool LeavesNothingToReview { get; }

    public string? NewsNotRead => NotCheckedWords.Said(_explained.NewsNotRead());

    public string? ReadByModel => _explained.NewsModelStanding is { } standing ? SummarySentences.ReadByModel(standing) : null;

    public int Page => _explained.AlertNumber;

    public ProfileKey Key => _explained.ProfileKey;

    public ScreeningAssessment Result => _explained.PairResult;

    public string Label => ResultLabels.Of(Result, _explained.Leaning);

    public bool IsMatch => _explained.IdentityDecision == IdentityDecision.Match;

    public IReadOnlyList<string> PendingVerifications => _explained.Disposition.PendingVerifications;

    public IEnumerable<NewsIdentifier> StatedInTheNews => _explained.NewsDigests.SelectMany(digest => digest.People).Where(person => person.Match == NewsMatch.ProfileName).SelectMany(person => person.Identifiers);

    public IReadOnlyList<ExplanationSource> News => [.. _explained.Sources.Where(source => source.UsedFor != SourceUse.ProfileRecord)];

    public IEnumerable<string> Supporting() => _explained.Support.Select(evidence => CodeCatalog.Name(evidence.Group));

    public IEnumerable<string> Against()
    {
        if (_explained.Conflicts.Count > 0) return _explained.Conflicts.Select(evidence => CodeCatalog.Name(evidence.Group));
        var stated = _explained.IdentityDecision == IdentityDecision.NoMatch ? _explained.ReasonCodes.Take(1) : Fields.SelectMany(field => field.DifferencesFromTheNews);
        return stated.Select(Reason).OfType<string>();
    }

    public string Grounds() => Result == ScreeningAssessment.NotApplicable ? WhoeverItIs(ConditionsJudged()) : JoinParts([Identity + Because(IdentityReasons()), ConditionsJudged()]);

    public string InternalMaterial() => Sentence(JoinParts([CustomerMaterial(), Key.IsOfDocument ? NotOfTheList(Key) : ListMaterial()]));

    public string CustomerMaterial() => CustomerData(Side, Fields.Where(field => field.Own is not null).Select(field => field.Name));

    public string Weighing()
    {
        var outcomes = Fields.GroupBy(field => field.Outcome).OrderBy(group => Array.IndexOf(OutcomesInOrder, group.Key)).Select(group => Outcome(group.Key, [.. group.Select(field => field.Name)]));
        var support = _explained.Support.Count == 0 ? NothingSupports : CandidateWords.Supporting(Join(_explained.Support.Select(evidence => OfStrength(evidence.Group, evidence.Strength))));
        IEnumerable<string> against = Against().Any() ? [CandidateWords.Against(Join(Against()))] : [];
        return Sentence(JoinParts(outcomes)) + Sentence(JoinParts([support, .. against, Weighed(_explained.IdentityDecision)]));
    }

    public string Conclusion() => (IsConcluded ? Decided() : LeftOpen()) + SoConcluded(ConditionsJudged(), Label) + WhatWouldChange() + Recommendation();

    private string Side => _explained.ScreensRelatedParty ? Related : Customer;

    private bool IsConcluded => _explained.IdentityDecision is IdentityDecision.Match or IdentityDecision.NoMatch;

    private string Identity => CandidateWords.Identity(_explained.IdentityDecision, _isEntity);

    private IEnumerable<string> IdentityReasons() => IsConcluded ? _explained.ReasonCodes.Take(1)
        : _explained.ReasonCodes.Concat(_explained.PairReasonCodes.Where(code => code == AssessmentPolicy.AttachedNewsDisagreesWithProfile));

    private string ConditionsJudged() => OfConditions(_explained.SourceConditions.Select(condition =>
        Condition(CodeCatalog.Name(condition.Type), condition.Status, condition.Status == ConditionStatus.Hit ? "" : Because(condition.ReasonCodes))));

    private string ListMaterial()
    {
        IEnumerable<string> notes = _explained.Sources.Any(source => source.Id == NewsItem.NotesSourceId(Key)) ? [CandidateWords.ProfileNotes] : [];
        var data = ListData(Key.ToString(), Join(_explained.SourceCategories), Join([.. Fields.Where(field => field.Listed is not null).Select(field => field.Name), .. notes]));
        string[] died = _profile.IsRecordedAsDead ? [Died(_profile.DeathDates)] : [];
        string[] status = _profile.IsRecordedAsActive ? [] : [NotActive(_profile.RecordStatus!)];
        return JoinParts([data, .. died, .. status]);
    }

    private string Decided() => DecidedBy(Decisive() is { Length: > 0 } evidence ? evidence : Reason(_explained.ReasonCodes[0])!, Identity);

    private string LeftOpen() => LeftOpenBy(Identity, Because(IdentityReasons()))
        + (Decisive() is { Length: > 0 } evidence ? MainEvidence(evidence) : "")
        + (_missingOfCustomer.Count > 0 ? MissingOfCustomer(Join(_missingOfCustomer.Select(CodeCatalog.Name))) : "");

    private string Decisive() => Join(_explained.DecisiveEvidence().Select(evidence =>
        CodeCatalog.Name(evidence.Group) + CodeCatalog.Name(evidence.Status) + Because(evidence.Detail?.Split(EvidenceDetails.Separator) ?? [])));

    private string WhatWouldChange()
    {
        if (IsConcluded) return ChangesOnlyIfWrong;
        var changes = _explained.WouldChangeIf.Where(change => change.Decision != _explained.IdentityDecision)
            .Select(change => Would(ContrastWords.Assumed(change), CandidateWords.Identity(change.Decision, _isEntity))).ToList();
        return changes.Count == 0 ? ReviewAllEvidence : WouldChange(changes);
    }

    private string Recommendation()
    {
        var (recommendation, reasons, pending) = _explained.Disposition;
        var names = reasons.Select(Reason).OfType<string>();
        return (recommendation is { } advised ? Recommended(advised, Because(reasons)) : NoRecommendation(Join(names)))
            + (pending.Count > 0 && !LeavesNothingToReview ? SummarySentences.PendingVerifications(Join(pending.Select(Reason).OfType<string>())) : "");
    }
}
