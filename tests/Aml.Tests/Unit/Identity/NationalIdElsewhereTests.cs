using Aml.Core.Identity;
using Aml.Core.Normalization;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Tests.Unit.Identity;

/// <summary>
/// Where the customer's national ID stands elsewhere on the Profile (a document of another type, an other identifier) beside
/// a valid Profile national ID three positions away, the gate looks for it by the loose key (<c>DocumentNumbers.Key</c>): a
/// hit cancels NATIONAL_ID_CONFLICT (identity-rules.md#hard-conflict-gate). These rows pin today's result for each written
/// form. The rows with <c>cancelled</c> false are open for a ruling: the number is written there, yet the conflict stands
/// and the pair concludes NO_MATCH (or, where the labelled number sits in a second national-ID document, that document is
/// not a valid number and the conflict does not fire). They record current behaviour, not a judgment that it is right.
/// The Profile has no date of birth, so no agreeing date downgrades the conflict. Invented person 張文華, male, born
/// 1980-05-20; invented check-digit-valid numbers.
/// </summary>
public class NationalIdElsewhereTests
{
    private static readonly DateOnly AsOf = new(2026, 12, 3);
    private static readonly PartialDate Born = new(1980, 5, 20);
    private const string Own = "A123456789";
    private const string ProfileId = "A124556788";

    [Theory]
    // where: OTHER = an other identifier, PASSPORT = a passport document, NATIONAL_ID = a second national-ID document.
    [InlineData("OTHER", "A123456789", true, "REVIEW", null)]
    [InlineData("OTHER", "A-1234-56789", true, "REVIEW", null)]
    [InlineData("OTHER", "a123456789", true, "REVIEW", null)]
    [InlineData("OTHER", "Ａ１２３４５６７８９", true, "REVIEW", null)]
    [InlineData("OTHER", "ID: A123456789", false, "NO_MATCH", ReasonCodes.NationalIdConflict)]
    [InlineData("OTHER", "ID A123456789", false, "NO_MATCH", ReasonCodes.NationalIdConflict)]
    [InlineData("OTHER", "身分證 A123456789", false, "NO_MATCH", ReasonCodes.NationalIdConflict)]
    [InlineData("OTHER", "A123456789 / B234567890", false, "NO_MATCH", ReasonCodes.NationalIdConflict)]
    [InlineData("OTHER", "A123456789 (舊證號)", false, "NO_MATCH", ReasonCodes.NationalIdConflict)]
    [InlineData("OTHER", "A123456789(A)", false, "NO_MATCH", ReasonCodes.NationalIdConflict)]
    [InlineData("PASSPORT", "A123456789", true, "REVIEW", null)]
    [InlineData("PASSPORT", "ID A123456789", false, "NO_MATCH", ReasonCodes.NationalIdConflict)]
    [InlineData("PASSPORT", "身分證 A123456789", false, "NO_MATCH", ReasonCodes.NationalIdConflict)]
    [InlineData("NATIONAL_ID", "ID A123456789", false, "REVIEW", null)]
    [InlineData("NATIONAL_ID", "身分證 A123456789", false, "REVIEW", null)]
    public void The_customer_number_written_elsewhere_on_the_profile(string where, string written, bool cancelled, string decision, string? hard)
    {
        Assert.True(TaiwanIds.IsNationalId(Own) && TaiwanIds.IsNationalId(ProfileId));
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, Born, ["TW"], null, null, null, null, [], []) with
        {
            Document = new Document("TW_NATIONAL_ID", Own),
        };
        var national = new Document("TW_NATIONAL_ID", ProfileId);
        var p = new SourceProfile("DJ:1", Gender.Male, ["張文華"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], [], null, [], []);
        p = where switch
        {
            "OTHER" => p with { Documents = [national], OtherIdentifiers = [new OtherIdentifier("Reference", written)] },
            "PASSPORT" => p with { Documents = [national, new Document("PASSPORT", written, "TW")] },
            _ => p with { Documents = [national, new Document("TW_NATIONAL_ID", written)] },
        };

        var ids = HardConflictGate.CompareNationalIds(s, p);
        var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf);
        // In every row the loose key finds the number exactly where the comparable key reads it as the customer's.
        Assert.Equal(cancelled, DocumentNumbers.ComparableKey(written) == Own);
        Assert.Equal((cancelled, decision, hard), (ids.SharesNumber, Code(r.Decision), r.HardConflict));
    }

    private static string Code(IdentityDecision d) => d switch
    {
        IdentityDecision.Match => "MATCH",
        IdentityDecision.NoMatch => "NO_MATCH",
        IdentityDecision.ProbableMatch => "PROBABLE_MATCH",
        _ => "REVIEW",
    };
}
