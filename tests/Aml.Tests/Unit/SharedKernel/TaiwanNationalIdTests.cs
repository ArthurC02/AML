using Aml.Core.SharedKernel.Normalization.Documents;

namespace Aml.Tests.Unit.SharedKernel;

/// <summary>
/// The Taiwan national ID as a value (identity-rules.md#hard-conflict-gate): a letter, gender digit 1 (man) or 2 (woman),
/// eight digits, the last the check digit (the letter's code 10 to 35 split into tens + units × 9, the eight digits weighted
/// 8 to 1, the check digit making the sum a multiple of 10). Invented numbers. Two IDs materially different (the gate's
/// rule): Unit/IdentityAdjudication/NationalIdMaterialDifferenceTests.
/// </summary>
[Unit(typeof(TaiwanNationalId))]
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
}
