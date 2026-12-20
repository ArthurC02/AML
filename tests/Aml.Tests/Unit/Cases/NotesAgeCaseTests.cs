using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using static Aml.Tests.NotesAgeInputs;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// Implausible age at a dated event of the Profile notes, advisory (identity-adjudication.md#implausible-age-at-a-dated-document-advisory),
/// in the score and the explanation. The hint itself: Unit/IdentityAdjudication/NotesAgeTests. Invented text; the customer is
/// born 2002-06-15, the Profile 張文華 / Chang Wen-hua has no birth date.
/// </summary>
[Unit(typeof(ScoringRule), typeof(ExplanationBuilder), typeof(CaseAnalyzer))]
public class NotesAgeCaseTests
{
    [Fact]
    public void A_hint_is_review_on_row_one_with_the_event_and_the_sentence_and_no_score_item()
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Profile("Chang Wen-hua was charged in 2005. He was convicted on 12 March 2007."), []);
        Assert.Equal((IdentityDecision.Review, 1, ReasonCodes.AgeImplausibleAtDocument), (r.Decision, r.Stage3Row, r.ReasonCodes[0]));
        Assert.Equal("名單附註（名單資料_1.txt:20 Profile 第 1 句）記載名單人物「charged」於 2005，當時客戶最多 3 歲；未自動判定，請覆核", r.Evidence[EvidenceGroup.TemporalRole].Note);
        Assert.Equal("DJ:1#notes", Assert.Single(r.Evidence[EvidenceGroup.TemporalRole].Sources!)); // the notes the hint rests on
        var score = ScoringRule.Identity(r, entityRecord: false);
        Assert.Empty(score.Applied);
        Assert.DoesNotContain(score.Items, i => i.Code == ReasonCodes.AgeImplausibleAtDocument);

        var before = IdentityDecisionPolicy.Decide(Customer(), Profile("Chang Wen-hua defrauded investors between 1996 and 1999."), []);
        Assert.Equal("名單附註（名單資料_1.txt:20 Profile 第 1 句）記載名單人物「defrauded」於 1996，當時客戶尚未出生；未自動判定，請覆核", before.Evidence[EvidenceGroup.TemporalRole].Note);
        // In the customer's birth year the customer may already be born: at most 0, not "not yet born".
        var birthYear = IdentityDecisionPolicy.Decide(Customer(), Profile("Chang Wen-hua was charged in 2002."), []);
        Assert.Equal("名單附註（名單資料_1.txt:20 Profile 第 1 句）記載名單人物「charged」於 2002，當時客戶最多 0 歲；未自動判定，請覆核", birthYear.Evidence[EvidenceGroup.TemporalRole].Note);
    }

    [Fact]
    public void The_explanation_leads_with_the_notes_hint_and_names_its_source_among_the_conflicts()
    {
        var p = Profile("Chang Wen-hua was charged in 2005.");
        var input = new CaseInput(Customer(), [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var a = CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27));
        var h = Assert.Single(ExplanationBuilder.Build(input, a).Hits);
        Assert.StartsWith("名單附註（名單資料_1.txt:20 Profile 第 1 句）記載名單人物「charged」於 2005，當時客戶最多 3 歲；未自動判定，請覆核。相符：", h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
        Assert.Contains("不一致：名單附註事件時的年齡", h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
    }
}
