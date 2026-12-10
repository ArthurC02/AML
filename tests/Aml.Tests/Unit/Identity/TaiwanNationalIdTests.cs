using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Tests.Unit.Identity;

/// <summary>
/// The Taiwan national ID as a value (identity-rules.md#hard-conflict-gate): a letter, gender digit 1 (man) or 2 (woman),
/// eight digits, the last the check digit (the letter's code 10 to 35 split into tens + units × 9, the eight digits weighted
/// 8 to 1, the check digit making the sum a multiple of 10); two IDs at least three positions apart are materially
/// different; the gate reads its gender digit against a stated gender. Invented numbers.
/// </summary>
public class TaiwanNationalIdTests
{
    [Theory]
    [InlineData("A123456789", "Male")]         // 1 + 8+14+18+20+20+18+14+8 = 121: check 9
    [InlineData("A223456781", "Female")]       // 121 + 8 = 129: check 1
    [InlineData("A123456788", null)]           // wrong check digit
    [InlineData("A12345678", null)]            // nine characters
    [InlineData("A1234567890", null)]          // eleven characters
    [InlineData("a123456789", null)]           // lower case: the callers pass the upper-cased comparison key
    [InlineData("Ä123456789", null)]           // a letter outside the table
    [InlineData("A323456783", null)]           // second character 3, its sum's check digit right (137: check 3)
    [InlineData("A1234567A9", null)]           // a letter among the digits
    [InlineData(null, null)]
    public void An_id_is_read_only_with_its_format_and_check_digit(string? key, string? gender)
    {
        var id = TaiwanNationalId.Read(key);
        Assert.Equal(gender, id?.Gender.ToString());
        Assert.Equal(gender is null ? null : key, id?.Key);
    }

    [Theory]
    [InlineData("A123456789", 0, false)]
    [InlineData("A123656789", 1, false)]       // the fifth character's weight 5: a change of 2 keeps the check digit
    [InlineData("A123456798", 2, false)]
    [InlineData("A124556788", 3, true)]
    [InlineData("B234567894", 10, true)]       // 10 + 16+21+24+25+24+21+16+9 = 166: check 4
    public void Positions_apart_and_the_material_difference(string other, int positions, bool material)
    {
        var own = TaiwanNationalId.Read("A123456789")!.Value;
        var read = TaiwanNationalId.Read(other)!.Value;
        Assert.Equal((positions, material), (own.DifferingPositions(read), own.IsMateriallyDifferent(read)));
        Assert.Equal((positions, material), (read.DifferingPositions(own), read.IsMateriallyDifferent(own)));
    }

    // Written in a number: the ID's ten characters occur in the number's loose key (width and case folded, spaces and
    // punctuation dropped, a mask marker kept), with anything beside them (identity-rules.md#hard-conflict-gate, user 2026-12-10).
    [Theory]
    [InlineData("A123456789", true)]
    [InlineData("A-1234-56789", true)]
    [InlineData("a123456789", true)]
    [InlineData("Ａ１２３４５６７８９", true)]
    [InlineData("ID: A123456789", true)]
    [InlineData("身分證 A123456789", true)]
    [InlineData("A123456789 (舊證號)", true)]
    [InlineData("A123456789(A)", true)]
    [InlineData("B234567890 / A123456789", true)]
    [InlineData("XA123456789Z7", true)]       // a longer run containing the ten characters
    [InlineData("ｉｄ：ａ１２３４５６７８９", true)]
    [InlineData("A12345678", false)]           // nine of the ten
    [InlineData("A123456788", false)]          // one character off
    [InlineData("A12345 X 6789", false)]       // a letter between its characters
    [InlineData("123456789A", false)]          // its characters in another order
    [InlineData("ID: B123456780", false)]
    [InlineData("", false)]
    public void An_id_is_written_in_a_number_where_its_key_occurs_in_the_loose_key(string written, bool found) =>
        Assert.Equal(found, TaiwanNationalId.Read("A123456789")!.Value.IsWrittenIn(written));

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
        var p = new SourceProfile("DJ:1", null, ["張文華"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], [], null, [], []);
        (s, p) = customerSide ? (s with { Document = id, Gender = stated }, p) : (s, p with { Documents = [id], Gender = stated });
        Assert.Equal(suspect, HardConflictGate.CompareNationalIds(s, p).Suspect);
    }
}
