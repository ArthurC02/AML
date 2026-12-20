using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// Direct name and birth match (identity-adjudication.md#direct-name-and-birth-match) in the explanation and the Case view:
/// the Case a document match leaves. The rule itself: Unit/IdentityAdjudication/DirectNameBirthMatchTests. Invented person:
/// 阮彥澄 / Juan Yen-cheng, male, born 1980-05-20.
/// </summary>
[Unit(typeof(ExplanationBuilder), typeof(CaseViews), typeof(CaseAnalyzer))]
public class DirectNameBirthMatchCaseTests
{
    private const string Han = "阮彥澄";
    private const string Roman = "Juan Yen-Cheng";
    private static readonly PartialDate Born = new(1980, 5, 20);
    private static readonly Document Passport = new("PASSPORT", "P00123456", "TW");

    // The NAME evidence's note, which the conclusion quotes.
    private const string MatchNote = "依 TW 姓名統計，讀法 阮＋彥澄：姓氏 49,289 人，名字在前 100 名外（以 4,094 人計），估計同名同姓 43.2 人，上限 100";

    private static ScreenedSubject Customer() =>
        new(SubjectRole.Customer, null, [Han, Roman], Gender.Male, Born, ["TW"], null, null, null, null, [], []);

    private static SourceProfile Profile() =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, [Roman, Han], [Born], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static HitExplanation Explain(ScreenedSubject s, SourceProfile p, out HitResult hit)
    {
        var input = new CaseInput(s, [new CandidateRow(Han, new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var analysis = CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 12, 2));
        hit = Assert.Single(analysis.Hits);
        return Assert.Single(ExplanationBuilder.Build(input, analysis).Hits);
    }

    [Fact]
    public void The_case_is_left_as_a_document_match_leaves_it_and_the_explanation_says_which_rule()
    {
        var byName = Explain(Customer(), Profile(), out var nameHit);
        var byDocument = Explain(Customer() with { Document = Passport }, Profile() with { Documents = [Passport] }, out var documentHit);

        Assert.Equal(IdentityDecision.Match, nameHit.Identity.Decision);
        Assert.Equal((documentHit.PairResult, documentHit.ReviewPriority, documentHit.Disposition.Recommendation),
            (nameHit.PairResult, nameHit.ReviewPriority, nameHit.Disposition.Recommendation));
        Assert.Equal(documentHit.PairReasonCodes, nameHit.PairReasonCodes);
        Assert.Equal(documentHit.Disposition.ReasonCodes, nameHit.Disposition.ReasonCodes);
        Assert.Equal(documentHit.Disposition.PendingChecks, nameHit.Disposition.PendingChecks);
        Assert.StartsWith($"身分判斷：是同一人（MATCH），名單與受檢對象的姓名、完整出生日期、性別及國籍相符，且姓名在該國不常見（{MatchNote}）；", byName.Summary.Conclusion, StringComparison.Ordinal);
        Assert.Contains("系統判定身分，由人員決定處置。", byName.Summary.Conclusion, StringComparison.Ordinal);
        Assert.StartsWith("身分判斷：是同一人（MATCH），名單與受檢對象的證件號碼、類型及發證國相符；", byDocument.Summary.Conclusion, StringComparison.Ordinal);

        var summary = CaseViews.Hit(new CaseId("C1"), 1, byName);
        Assert.Equal([new EvidenceLine(EvidenceGroup.DateOfBirth, ComparisonStatus.Exact, Strength.High, null)], summary.DecisiveEvidence);
    }
}
