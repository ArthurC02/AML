using Aml.Core.SharedKernel;
using Aml.Infra.PartiesAndLists.Txt;

namespace Aml.Tests.Unit.PartiesAndLists;

[Unit(typeof(ContactAddressReader))]
public class ContactAddressReaderTests
{
    [Theory]
    [InlineData("永久地址(國家)|地址|臺北市中正區範例路1號|國家|Taiwan", "永久地址:臺北市中正區範例路1號", "")]
    [InlineData("永久地址(國家)|地址|國家|Taiwan", "", "FIELD_BLANK:永久地址")]
    public void A_blank_address_is_missing_not_the_next_label(string lines, string addresses, string findings)
    {
        var found = new List<Finding>();
        var read = ContactAddressReader.Read(lines.Split('|'), found);
        Assert.Equal((addresses, findings), (string.Join(",", read.Select(a => $"{a.Role}:{a.Raw}")), string.Join(",", found)));
    }
}
