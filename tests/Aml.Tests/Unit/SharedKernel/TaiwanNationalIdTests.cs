using Aml.Core.SharedKernel.Normalization.Identifications;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(TaiwanNationalId))]
public class TaiwanNationalIdTests
{
    [Theory]
    [InlineData("A123456789", "Male")]
    [InlineData("A223456781", "Female")]
    [InlineData("A123456788", null)]
    [InlineData("A12345678", null)]
    [InlineData("A1234567890", null)]
    [InlineData("a123456789", null)]
    [InlineData("Ä123456789", null)]
    [InlineData("A323456783", null)]
    [InlineData("A1234567A9", null)]
    [InlineData(null, null)]
    public void An_id_is_read_only_with_its_format_and_check_digit(string? key, string? gender)
    {
        var id = TaiwanNationalId.Read(key);
        Assert.Equal(gender, id?.Gender.ToString());
        Assert.Equal(gender is null ? null : key, id?.Key);
    }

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
    [InlineData("XA123456789Z7", true)]
    [InlineData("ｉｄ：ａ１２３４５６７８９", true)]
    [InlineData("A12345678", false)]
    [InlineData("A123456788", false)]
    [InlineData("A12345 X 6789", false)]
    [InlineData("123456789A", false)]
    [InlineData("ID: B123456780", false)]
    [InlineData("", false)]
    public void An_id_is_written_in_a_number_where_its_key_occurs_in_the_loose_key(string written, bool found) =>
        Assert.Equal(found, TaiwanNationalId.Read("A123456789")!.Value.IsWrittenIn(written));
}
