using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>The hard-conflict gate reads a Taiwan national ID's gender digit against a stated gender. Invented numbers.</summary>
[Unit(typeof(NationalIdComparison))]
public class NationalIdGenderDigitTests
{
    // The source-quality downgrade (identity-rules.md#source-quality-downgrade): a valid ID's gender digit contradicts its
    // holder's stated gender only as man against woman or woman against man; no stated gender, or a value that is neither
    // ((Gender)2), contradicts nothing. On the customer's side and on the Profile's.
    [Theory]
    [InlineData(true, "A123456789", Gender.Female, true)]
    [InlineData(true, "A223456781", Gender.Male, true)]
    [InlineData(true, "A123456789", Gender.Male, false)]
    [InlineData(true, "A223456781", Gender.Female, false)]
    [InlineData(true, "A123456789", (Gender)2, false)]
    [InlineData(true, "A223456781", (Gender)2, false)]
    [InlineData(true, "A123456789", null, false)]
    [InlineData(false, "A123456789", Gender.Female, true)]
    [InlineData(false, "A223456781", Gender.Male, true)]
    [InlineData(false, "A123456789", Gender.Male, false)]
    [InlineData(false, "A223456781", Gender.Female, false)]
    [InlineData(false, "A123456789", (Gender)2, false)]
    [InlineData(false, "A223456781", (Gender)2, false)]
    [InlineData(false, "A123456789", null, false)]
    public void A_gender_digit_contradicts_only_the_opposite_stated_gender(bool customerSide, string number, Gender? stated, bool suspect)
    {
        var id = new Document("TW_NATIONAL_ID", number);
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], null, null, ["TW"], null, null, null, null, [], []);
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), null, ["張文華"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], [], null, [], []);
        (s, p) = customerSide ? (s with { Document = id, Gender = stated }, p) : (s, p with { Documents = [id], Gender = stated });
        Assert.Equal(suspect, NationalIdComparison.CompareNationalIds(s, p).Suspect);
    }
}
