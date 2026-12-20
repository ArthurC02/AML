using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.PartiesAndLists.Txt;

namespace Aml.Tests.Integration.IdentityAdjudication;

/// <summary>
/// A birth date the Profile's English notes state (identity-adjudication.md#birth-date-stated-in-the-profile-notes):
/// every layout of spaces and line breaks of a birth statement on a new line is read and blocks, none concludes
/// NO_MATCH. Invented text; the customer is born 1980-05-20, the Profile 張文華 / Chang Wen-hua has no birth date.
/// </summary>
[Integration(typeof(IdentityDecisionPolicy))]
public class NotesBirthLayoutTests
{
    private static readonly PartialDate Born = new(1980, 5, 20);
    private static readonly Document Id = new("TW_NATIONAL_ID", "A123456789", "TW");

    private static ScreenedSubject Customer(Document? document = null, PartialDate? dob = null) =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, dob ?? Born, ["TW"], document, null, null, null, [], []);

    // The Profile read from an invented TXT export, the notes after "Watchlist ProfileNotes: ".
    private static SourceProfile TxtProfile(string notes) => ProfileExportReader.ParseProfile(string.Join('\n',
        "Profile_ID:\t1", "記錄類型:\tPerson", "性別:\tMale", "已故?:\tFalse", "狀態:\tActive",
        "主要名稱:", "編號\t名字\t姓", "1\tWen-hua\tChang", "OSN\t張文華",
        "國家資料:", "編號\t類型\t國家", "1\tCitizenship\tTaiwan",
        "類別:", "編號\t描述1\t描述2", "1\tSpecial Interest Person (SIP)\tFraud",
        $"Watchlist ProfileNotes: {notes}") + "\n");

    private static IdentityResult DecideWithId(SourceProfile p) => IdentityDecisionPolicy.Decide(Customer(Id), p with { Documents = [Id] }, []);

    [Theory]
    // With a break before the name the statement opens a line, so it must block; none may conclude NO_MATCH.
    [InlineData(new[] { "Previous entry", "Chang", "Wen-hua", "was", "born", "in", "1950." }, 0, 32)]
    [InlineData(new[] { "Prior entry", "Second entry", "Chang", "Wen-hua", "was", "born", "on", "12", "March", "1950." }, 1, 256)]
    public void Every_layout_of_a_birth_statement_on_a_new_line_is_read(string[] words, int beforeName, int expected)
    {
        // Every placement of a space or a line break at the boundaries between the blocks.
        var (blocked, noMatch) = (0, 0);
        for (var mask = 0; mask < 1 << (words.Length - 1); mask++)
        {
            var text = words[0];
            for (var b = 0; b < words.Length - 1; b++) text += (((mask >> b) & 1) == 1 ? "\n" : " ") + words[b + 1];
            var r = DecideWithId(TxtProfile("Profile: " + text));
            if (((mask >> beforeName) & 1) == 1 && r.Decision == IdentityDecision.ProbableMatch
                && r.ReasonCodes.SequenceEqual([ReasonCodes.UniqueIdentifierAgreement, ReasonCodes.NotesBirthDateConflict]))
                blocked++;
            if (r.Decision == IdentityDecision.NoMatch) noMatch++;
        }
        Assert.Equal((expected, 0), (blocked, noMatch));
    }

    public static TheoryData<string, string, IdentityDecision> OtherGateRules => new()
    {
        // The Profile person died before the customer was born (validated).
        { "death", ReasonCodes.DeathBeforeCustomerBirth, IdentityDecision.NoMatch },
        // The Profile's own gender field is opposite to the customer's (validated).
        { "gender", ReasonCodes.GenderConflict, IdentityDecision.NoMatch },
        // A director at 15, before 2023 when adulthood was 20 (pending: REVIEW).
        { "role", ReasonCodes.ImpossibleRoleAtReportedEvent, IdentityDecision.Review },
    };
}
