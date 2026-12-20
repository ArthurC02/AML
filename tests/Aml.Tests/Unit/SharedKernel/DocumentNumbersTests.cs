using Aml.Core.SharedKernel.Normalization.Documents;

namespace Aml.Tests.Unit.SharedKernel;

/// <summary>A document number's comparable key: a placeholder written as a number is no number.</summary>
[Unit(typeof(DocumentNumbers))]
public class DocumentNumbersTests
{
    // A placeholder written as a number: one digit after a letter prefix, or a plain run of digits over the whole number.
    [Theory]
    [InlineData("P0000000", "PASSPORT", false)]
    [InlineData("AB1111111", "PASSPORT", false)]
    [InlineData("1234567", "PASSPORT", false)]
    [InlineData("0123456", "PASSPORT", false)]
    [InlineData("7654321", "PASSPORT", false)]
    [InlineData("9876543210", "PASSPORT", false)]
    [InlineData("P1234567", "PASSPORT", true)]          // a run after a letter is not caught
    [InlineData("8901234", "PASSPORT", true)]           // a run that wraps is not caught
    [InlineData("0000000A", "PASSPORT", true)]          // digits before a letter are not caught
    [InlineData("1234568", "PASSPORT", true)]
    [InlineData("ABCD1", "PASSPORT", true)]             // one digit is no digit repeated
    [InlineData("AB11", "PASSPORT", false)]
    [InlineData("A123456789", "TW_NATIONAL_ID", true)]  // a valid check digit is never caught
    [InlineData("F222222222", "TW_NATIONAL_ID", true)]
    [InlineData("J111111111", "TW_NATIONAL_ID", true)]
    // A registration number: a value without a digit (a status word) is no number.
    [InlineData("UNREGISTERED", "REGISTRATION_NUMBER", false)]
    [InlineData("Pending", "REGISTRATION_NUMBER", false)]
    [InlineData("AB123456", "REGISTRATION_NUMBER", true)]
    [InlineData("ABCDEFGH", "PASSPORT", true)]          // the digit rule is the registration number's only
    public void Placeholder_numbers_are_no_numbers(string number, string type, bool kept) =>
        Assert.Equal(kept, DocumentNumbers.ComparableKey(number, type) is not null);
}
