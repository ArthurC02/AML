using Aml.Core.SharedKernel.Normalization.Identifications;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(IdentificationNumbers))]
public class IdentificationNumbersTests
{
    [Theory]
    [InlineData("P0000000", "PASSPORT", false)]
    [InlineData("AB1111111", "PASSPORT", false)]
    [InlineData("1234567", "PASSPORT", false)]
    [InlineData("0123456", "PASSPORT", false)]
    [InlineData("7654321", "PASSPORT", false)]
    [InlineData("9876543210", "PASSPORT", false)]
    [InlineData("P1234567", "PASSPORT", true)]
    [InlineData("8901234", "PASSPORT", true)]
    [InlineData("0000000A", "PASSPORT", true)]
    [InlineData("1234568", "PASSPORT", true)]
    [InlineData("ABCD1", "PASSPORT", true)]
    [InlineData("AB11", "PASSPORT", false)]
    [InlineData("A123456789", "TW_NATIONAL_ID", true)]
    [InlineData("F222222222", "TW_NATIONAL_ID", true)]
    [InlineData("J111111111", "TW_NATIONAL_ID", true)]
    [InlineData("A800000014", "TW_RESIDENT_CERTIFICATE", true)]
    [InlineData("AC01234567", "TW_RESIDENT_CERTIFICATE", true)]
    [InlineData("A800000001", "TW_RESIDENT_CERTIFICATE", false)]
    [InlineData("AC01234568", "TW_RESIDENT_CERTIFICATE", false)]
    [InlineData("AE01234567", "TW_RESIDENT_CERTIFICATE", false)]
    [InlineData("A123456789", "TW_RESIDENT_CERTIFICATE", false)]
    [InlineData("AB42", "TW_RESIDENT_CERTIFICATE", false)]
    [InlineData("AA11111111", "TW_RESIDENT_CERTIFICATE", false)]
    [InlineData("H888888888", "TW_RESIDENT_CERTIFICATE", false)]
    [InlineData("AB42", "PASSPORT", true)]
    [InlineData("MAR-1980", "PASSPORT", false)]
    [InlineData("MAR1980", "PASSPORT", true)]
    [InlineData("UNREGISTERED", "REGISTRATION_NUMBER", false)]
    [InlineData("Pending", "REGISTRATION_NUMBER", false)]
    [InlineData("AB123456", "REGISTRATION_NUMBER", true)]
    [InlineData("ABCDEFGH", "PASSPORT", true)]
    public void Placeholder_numbers_are_no_numbers(string number, string type, bool kept) =>
        Assert.Equal(kept, IdentificationNumbers.ComparableKey(number, type) is not null);
}
