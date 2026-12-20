using Aml.Core.Cases;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// A birth date the Profile's English notes state for the Profile person (identity-adjudication.md#birth-date-stated-in-the-profile-notes)
/// in the score, the catalog's text and the explanation. The rule itself: Unit/IdentityAdjudication/NotesBirthTests. Invented text;
/// the customer is born 1980-05-20, the Profile 張文華 / Chang Wen-hua has no birth date.
/// </summary>
[Unit(typeof(CodeCatalog), typeof(ScoringRule), typeof(ExplanationBuilder), typeof(CaseAnalyzer))]
public class NotesBirthCaseTests
{
    private static readonly PartialDate Born = new(1980, 5, 20);

    private static ScreenedSubject Customer(Document? document = null, PartialDate? dob = null) =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, dob ?? Born, ["TW"], document, null, null, null, [], []);

    private static SourceProfile Profile(string text, string? other = null) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華", "Chang Wen-hua"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [],
            Notes: new ProfileNotes($"Last Reviewed Date: 14-Sep-2026 {(other is null ? "" : $"Keywords: {other} ")}Profile: {text}", "名單資料_1.txt:20",
                [new ProfileNotePart("Last Reviewed Date", "14-Sep-2026"), .. other is null ? Array.Empty<ProfileNotePart>() : [new ProfileNotePart("Keywords", other)], new ProfileNotePart("Profile", text)]));

    private static IdentityResult Decide(string text, string? other = null) => IdentityDecisionPolicy.Decide(Customer(), Profile(text, other), []);

    [Fact]
    public void The_score_notes_it_beside_the_points_and_the_catalog_says_it_concludes_nothing()
    {
        var score = ScoringRule.Identity(Decide("Chang Wen-hua was born in 1950."), entityRecord: false);
        Assert.Contains(ScoringRule.CappedNotesBirthDateConflict, score.Applied);
        Assert.DoesNotContain(score.Items, i => i.Code == ReasonCodes.NotesBirthDateConflict);
        Assert.Contains("不自動判定", CodeCatalog.Find(ReasonCodes.NotesBirthDateConflict)!.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void The_age_hint_stays_beside_the_note_and_the_explanation_names_both()
    {
        // A customer of 2002: 3 at the 2005 charge, so the advisory hint shows; the notes' birth date decides nothing.
        var child = Customer(dob: new PartialDate(2002, 6, 15));
        var p = Profile("Chang Wen-hua was born on 12 March 1950. He was charged in 2005.");
        var r = IdentityDecisionPolicy.Decide(child, p, []);
        Assert.Equal((IdentityDecision.Review, (string?)null), (r.Decision, r.HardConflict));
        Assert.Equal(ReasonCodes.AgeImplausibleAtDocument, r.Evidence[EvidenceGroup.TemporalRole].Detail);
        const string note = "名單附註（名單資料_1.txt:20 Profile 第 1 句）記載名單人物出生日期 1950-03-12，附註所載出生日期都與客戶出生日期 2002-06-15 相差逾 2 年；未自動判定，請覆核";
        Assert.Equal(note, r.Evidence[EvidenceGroup.DateOfBirth].Note);

        var input = new CaseInput(child, [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var h = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27))).Hits);
        Assert.Contains($"{note}（NOTES_BIRTH_DATE_CONFLICT）", h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
        Assert.Equal((note, ReasonCodes.NotesBirthDateConflict), (h.Comparison[3].Note, h.Comparison[3].Difference));
        Assert.DoesNotContain("NO_MATCH", h.Summary.Conclusion, StringComparison.Ordinal);
    }
}
