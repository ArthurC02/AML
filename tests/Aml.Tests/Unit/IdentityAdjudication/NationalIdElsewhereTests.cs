using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>
/// The customer's national ID written anywhere on the Profile cancels NATIONAL_ID_CONFLICT (identity-rules.md#hard-conflict-gate,
/// user 2026-12-10): it is found when its ten characters occur in the loose key of a document number or an other identifier,
/// whatever label, note or second number stands beside it; a longer number containing them also counts; a mask marker
/// (`?`, `*`) among its characters does not. Cancelling leaves the pair to the other rules, never document support.
/// Notes and names are not read for it. Beside each written form stands a valid Profile national ID three positions away;
/// in the first theory the Profile has no date of birth, so no agreeing date downgrades the conflict and the rest is REVIEW. Invented person 張文華, male, born 1980-05-20; invented check-digit-valid numbers.
/// </summary>
[Unit(typeof(NationalIdComparison))]
public class NationalIdElsewhereTests
{
    private static readonly DateOnly AsOf = new(2026, 12, 3);
    private static readonly PartialDate Born = new(1980, 5, 20);
    private const string Own = "A123456789";
    private const string ProfileId = "A124556788";

    [Theory]
    // where: OTHER = an other identifier, PASSPORT = a passport document, NATIONAL_ID = a second national-ID document,
    // NOTES = the Profile's notes, NAMES = a Profile name.
    [InlineData("OTHER", "A123456789", true, "REVIEW", null)]
    [InlineData("OTHER", "A-1234-56789", true, "REVIEW", null)]
    [InlineData("OTHER", "a123456789", true, "REVIEW", null)]
    [InlineData("OTHER", "Ａ１２３４５６７８９", true, "REVIEW", null)]
    [InlineData("OTHER", "ID: A123456789", true, "REVIEW", null)]
    [InlineData("OTHER", "ID A123456789", true, "REVIEW", null)]
    [InlineData("OTHER", "身分證 A123456789", true, "REVIEW", null)]
    [InlineData("OTHER", "A123456789 / B234567890", true, "REVIEW", null)]
    [InlineData("OTHER", "A123456789 (舊證號)", true, "REVIEW", null)]
    [InlineData("OTHER", "A123456789(A)", true, "REVIEW", null)]
    [InlineData("OTHER", "ｉｄ：ａ１２３４５６７８９", true, "REVIEW", null)]
    [InlineData("OTHER", "XA123456789Z7", true, "REVIEW", null)]        // the accepted cost: a longer run containing the ID
    [InlineData("OTHER", "ID: B123456780", false, "NO_MATCH", ReasonCodes.NationalIdConflict)]   // another valid ID (B=11: 10 + 120, check 0)
    [InlineData("OTHER", "ID: A12345?6789", false, "NO_MATCH", ReasonCodes.NationalIdConflict)]  // masked: not the number written
    [InlineData("OTHER", "A12345*6789", false, "NO_MATCH", ReasonCodes.NationalIdConflict)]
    [InlineData("PASSPORT", "A123456789", true, "REVIEW", null)]
    [InlineData("PASSPORT", "ID A123456789", true, "REVIEW", null)]
    [InlineData("PASSPORT", "身分證 A123456789", true, "REVIEW", null)]
    // The labelled second national ID is no valid ID, so it raises no conflict of its own; the number is found in it too.
    [InlineData("NATIONAL_ID", "ID A123456789", true, "REVIEW", null)]
    [InlineData("NATIONAL_ID", "身分證 A123456789", true, "REVIEW", null)]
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

    // With the same name, nationality, full date of birth and reference on both sides, the cancelled conflict leaves stage 3
    // row 3: PROBABLE_MATCH, as when the other identifier is exactly the number. Not cancelled, the agreeing birth date
    // downgrades the conflict to REVIEW. Never MATCH: the written number is no document support.
    [Theory]
    [InlineData("ID: A123456789", "PROBABLE_MATCH", Stage3Rows.StrongSupport)]
    [InlineData("A1234567890", "PROBABLE_MATCH", Stage3Rows.StrongSupport)]
    [InlineData("A123456789", "PROBABLE_MATCH", Stage3Rows.StrongSupport)]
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
