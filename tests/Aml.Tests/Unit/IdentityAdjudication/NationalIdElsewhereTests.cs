using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(NationalIdComparison))]
public class NationalIdElsewhereTests
{
    private static readonly DateOnly AsOf = new(2026, 12, 3);
    private static readonly PartialDate Born = new(1980, 5, 20);
    private const string Own = "A123456789";
    private const string ProfileId = "A124556788";

    [Theory]
    [InlineData("OTHER", "ID: A123456789", true, "REVIEW", null)]
    [InlineData("OTHER", "XA123456789Z7", true, "REVIEW", null)]
    [InlineData("OTHER", "ID: B123456780", false, "NO_MATCH", ReasonCodes.NationalIdConflict)]
    [InlineData("OTHER", "ID: A12345?6789", false, "NO_MATCH", ReasonCodes.NationalIdConflict)]
    [InlineData("PASSPORT", "ID A123456789", true, "REVIEW", null)]
    [InlineData("NATIONAL_ID", "ID A123456789", true, "REVIEW", null)]
    [InlineData("NOTES", "ID A123456789", false, "NO_MATCH", ReasonCodes.NationalIdConflict)]
    [InlineData("NAMES", "A123456789", false, "NO_MATCH", ReasonCodes.NationalIdConflict)]
    public void The_customer_number_written_in_any_document_or_identifier_cancels_the_conflict(string where, string written, bool cancelled, string decision, string? hard)
    {
        Assert.True(TaiwanIds.IsNationalId(Own) && TaiwanIds.IsNationalId(ProfileId));
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, Born, ["TW"], null, null, null, null, [], []) with
        {
            Document = new Document("TW_NATIONAL_ID", Own),
        };
        var national = new Document("TW_NATIONAL_ID", ProfileId);
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], [], null, [], [], Documents: [national]);
        p = where switch
        {
            "OTHER" => p with { OtherIdentifiers = [new OtherIdentifier("Reference", written)] },
            "PASSPORT" => p with { Documents = [national, new Document("PASSPORT", written, "TW")] },
            "NATIONAL_ID" => p with { Documents = [national, new Document("TW_NATIONAL_ID", written)] },
            "NOTES" => p with { Notes = new ProfileNotes($"Profile: {written}", "名單資料_1.txt:1", [new ProfileNotePart("Profile", written)]) },
            _ => p with { Names = ["張文華", written] },
        };

        var ids = NationalIdComparison.CompareNationalIds(s, p);
        var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf);
        Assert.Equal((cancelled, !cancelled && hard is not null, decision, hard), (ids.SharesNumber, ids.Conflict, Code(r.Decision), r.HardConflict));
    }

    [Theory]
    [InlineData("ID: A123456789", "PROBABLE_MATCH", Stage3Rows.StrongSupport)]
    [InlineData(null, "REVIEW", null)]
    public void A_cancelled_conflict_leaves_the_pair_to_the_rest_of_the_evidence(string? written, string decision, int? row)
    {
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["Chang Wen-hua"], Gender.Male, Born, ["TW"], new Document("TW_NATIONAL_ID", Own),
            "R39284", null, null, [], []);
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, ["Chang Wen-hua"], [Born], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], [], null, [], [], Documents: [new Document("TW_NATIONAL_ID", ProfileId)],
            OtherIdentifiers: [new OtherIdentifier("Reference", "R39284"), .. written is null ? [] : new[] { new OtherIdentifier("Reference", written) }]);

        var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf);
        Assert.Equal((decision, row), (Code(r.Decision), r.Stage3Row));
        Assert.NotEqual(IdentityDecision.Match, r.Decision);
        Assert.Equal(written is null, r.ReasonCodes.Contains(ReasonCodes.NationalIdConflict));
    }

    private static string Code(IdentityDecision d) => d switch
    {
        IdentityDecision.Match => "MATCH",
        IdentityDecision.NoMatch => "NO_MATCH",
        IdentityDecision.ProbableMatch => "PROBABLE_MATCH",
        _ => "REVIEW",
    };
}
