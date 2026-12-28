using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(ScoringRule), typeof(ExplanationBuilder), typeof(CaseAnalyzer))]
public class NotesBirthCaseTests
{
    private static readonly PartialDate Born = new(1980, 5, 20);

    private static ScreenedSubject Customer(PartialDate dob) =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, dob, ["TW"], null, null, null, null, [], []);

    private static SourceProfile Profile(string text) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華", "Chang Wen-hua"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [],
            Notes: new ProfileNotes($"Last Reviewed Date: 14-Sep-2026 Profile: {text}", "名單資料_1.txt:20",
                [new ProfileNotePart("Last Reviewed Date", "14-Sep-2026"), new ProfileNotePart("Profile", text)]));

    [Fact]
    public void The_score_notes_it_beside_the_points()
    {
        var score = ScoringRule.Identity(IdentityDecisionPolicy.Decide(Customer(Born), Profile("Chang Wen-hua was born in 1950."), []), entityRecord: false);
        Assert.Contains(ScoringRule.CappedNotesBirthDateConflict, score.Applied);
        Assert.DoesNotContain(score.Items, i => i.Code == ReasonCodes.NotesBirthDateConflict);
    }

    [Fact]
    public void The_age_hint_stays_beside_the_note_and_the_explanation_names_both()
    {
        var child = Customer(new PartialDate(2002, 6, 15));
        var p = Profile("Chang Wen-hua was born on 12 March 1950. He was charged in 2005.");
        var r = IdentityDecisionPolicy.Decide(child, p, []);
        Assert.Equal((IdentityDecision.Review, (string?)null), (r.Decision, r.HardConflict));
        Assert.Equal(ReasonCodes.AgeImplausibleAtDocument, r.Evidence[EvidenceGroup.TemporalRole].Detail);
        const string note = "名單附註（名單資料_1.txt:20 Profile 第 1 句）記載名單人物出生日期 1950-03-12，附註所載出生日期都與客戶出生日期 2002-06-15 相差逾 2 年；未自動判定，請覆核";
        Assert.Equal(note, r.Evidence[EvidenceGroup.DateOfBirth].Note);

        var input = new CaseInput(child, [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var h = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27))).Alerts);
        Assert.Contains($"{note}（NOTES_BIRTH_DATE_CONFLICT）", h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
        Assert.Equal((note, ReasonCodes.NotesBirthDateConflict), (h.Comparison[3].Note, h.Comparison[3].Difference));
        Assert.DoesNotContain("NO_MATCH", h.Summary.Conclusion, StringComparison.Ordinal);
    }
}
