using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(ExplanationBuilder), typeof(CaseViews), typeof(CaseAnalyzer))]
public class DirectDocumentBirthMatchCaseTests
{
    private static readonly PartialDate Born = new(1980, 5, 20);
    private static readonly PartyIdentification Passport = new("PASSPORT", "P00123456", "TW");
    private static readonly DateOnly AsOf = new(2026, 12, 2);

    private static ScreenedSubject Customer() =>
        new(SubjectRole.Customer, null, ["阮彥澄"], Gender.Male, Born, ["TW"], null, null, null, null, [], []) { Identification = Passport };

    private static SourceProfile Profile() =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["阮彥誠"], [Born], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []) { Identifications = [Passport] };

    [Fact]
    public void The_explanation_names_the_document_the_full_birth_date_and_the_differing_name()
    {
        var input = new CaseInput(Customer(), [new CandidateRow("阮彥誠", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = Profile() },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var analysis = CaseAnalyzer.Analyze(input, asOf: AsOf);
        var alert = Assert.Single(ExplanationBuilder.Build(input, analysis).Alerts);

        Assert.StartsWith("身分判斷：是同一人（MATCH），名單與受檢對象的證件號碼、類型及發證國相符（證件類型 PASSPORT（發證國 TW）號碼相符），完整出生日期相同，"
            + "姓名不完全相同（NOT_IDENTICAL_AFTER_NORMALIZATION（Jaro-Winkler 0.82，Levenshtein 1，DISSIMILAR））；", alert.Summary.Conclusion, StringComparison.Ordinal);
        Assert.Contains("系統判定身分，由人員決定處置。", alert.Summary.Conclusion, StringComparison.Ordinal);
        Assert.Equal([new EvidenceLine(EvidenceGroup.Document, ComparisonStatus.Exact, Strength.Unique, null), new EvidenceLine(EvidenceGroup.DateOfBirth, ComparisonStatus.Exact, Strength.High, null)],
            CaseViews.Alert(new CaseId("C1"), 1, alert).DecisiveEvidence);
        Assert.Null(Assert.Single(alert.Comparison, r => r.Field == "證件號碼／統編").Note);
    }
}
