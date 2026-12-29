using Aml.Core.SharedKernel.Normalization.Identifications;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(IdentificationNumbers))]
public class IdentificationNumbersTests
{
    [Theory]
    [InlineData("AB1111111", "PASSPORT", false)]
    [InlineData("0123456", "PASSPORT", false)]
    [InlineData("7654321", "PASSPORT", false)]
    [InlineData("P1234567", "PASSPORT", true)]
    [InlineData("8901234", "PASSPORT", true)]
    [InlineData("0000000A", "PASSPORT", true)]
    [InlineData("1234568", "PASSPORT", true)]
    [InlineData("ABCD1", "PASSPORT", true)]
    [InlineData("AB11", "PASSPORT", false)]
    [InlineData("A123456789", "TW_NATIONAL_ID", true)]
    [InlineData("F222222222", "TW_NATIONAL_ID", true)]
    [InlineData("AB42", "PASSPORT", true)]
    [InlineData("MAR-1980", "PASSPORT", false)]
    [InlineData("MAR1980", "PASSPORT", true)]
    [InlineData("UNREGISTERED", "REGISTRATION_NUMBER", false)]
    [InlineData("AB123456", "REGISTRATION_NUMBER", true)]
    [InlineData("ABCDEFGH", "PASSPORT", true)]
    public void Placeholder_numbers_are_no_numbers(string number, string type, bool kept) =>
        Assert.Equal(kept, IdentificationNumbers.ComparableKey(number, type) is not null);

    [Theory]
    [InlineData("A800000014", true)]
    [InlineData("AC01234567", true)]
    [InlineData("A800000001", false)]
    [InlineData("AC01234568", false)]
    [InlineData("AE01234567", false)]
    [InlineData("A123456789", false)]
    [InlineData("AB42", false)]
    [InlineData("AA11111111", false)]
    [InlineData("H888888888", false)]
    public void A_resident_certificate_number_has_its_old_or_new_form_and_check_digit(string number, bool kept) =>
        Assert.Equal(kept, IdentificationNumbers.ComparableKey(number, "TW_RESIDENT_CERTIFICATE") is not null);
}
