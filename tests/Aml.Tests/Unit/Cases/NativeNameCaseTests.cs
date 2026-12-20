using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// Native-script name conflict (identity-adjudication.md#native-script-name-conflict) in the explanation. The signal itself:
/// Unit/IdentityAdjudication/NativeNameTests. Invented names.
/// </summary>
[Unit(typeof(ExplanationBuilder), typeof(CaseAnalyzer))]
public class NativeNameCaseTests
{
    private const string Roman = "Chang Wen-Hua";

    private static ScreenedSubject Customer(string[] names, PartialDate? dob = null, Document? document = null, string? reference = null) =>
        new(SubjectRole.Customer, null, names, Gender.Male, dob ?? new PartialDate(1980, 5, 20), ["TW"], document, reference, null, null, [], []);

    private static SourceProfile Profile(string[] names, PartialDate[]? dobs = null, Document? document = null, string? reference = null) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, names, dobs ?? [new PartialDate(1980)], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], [], null, [], [], Documents: document is null ? null : [document], OtherIdentifiers: reference is null ? null : [new OtherIdentifier("Ref", reference)]);

    [Fact]
    public void The_name_evidence_and_the_explanation_show_both_forms()
    {
        var s = Customer(["張文華", Roman]);
        var p = Profile([Roman, "章文華"]);
        var name = IdentityDecisionPolicy.Decide(s, p).Evidence[EvidenceGroup.Name];
        const string Note = "羅馬拼音姓名相同，但中文姓名不同：客戶姓名「張文華」、名單 DJ:1 姓名「章文華」；同音不同字可能是另一人，未自動判定，請覆核";
        Assert.Equal((Direction.Prerequisite, ComparisonStatus.Exact, ReasonCodes.NativeNameConflict, Note), (name.Direction, name.Status, name.Detail, name.Note));
        Assert.DoesNotContain(ReasonCodes.NativeNameConflict, HardConflictGate.ValidatedReasonCodes);
        // Romanised names that agree only as a variant keep that detail before the code.
        var variant = IdentityDecisionPolicy.Decide(s, Profile(["Zhang Wenhua", "章文華"])).Evidence[EvidenceGroup.Name];
        Assert.Equal((ComparisonStatus.Partial, $"{Findings.RomanizationVariant}；{ReasonCodes.NativeNameConflict}"), (variant.Status, variant.Detail));

        var input = new CaseInput(s, [new CandidateRow(Roman, new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var a = CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27));
        var h = Assert.Single(ExplanationBuilder.Build(input, a).Hits);
        Assert.StartsWith(Note + "（NATIVE_NAME_CONFLICT）。相符：", h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
        Assert.Equal(ReviewPriority.Normal, Assert.Single(a.Hits).ReviewPriority); // row 5
    }
}
