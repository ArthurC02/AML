using System.Buffers.Text;
using System.Text;
using Aml.Services.Host;

namespace Aml.Tests.Unit.Host;

/// <summary>The page tokens of the lists the API pages through.</summary>
[Unit(typeof(PageToken))]
public class PageTokenTests
{
    [Fact]
    public void A_page_token_round_trips_its_key()
    {
        var at = new DateTimeOffset(2026, 11, 4, 1, 2, 3, TimeSpan.Zero).AddTicks(1234567);
        Assert.True(PageToken.TryDecode(PageToken.Encode(at, "019a-c|1"), out var key));
        Assert.Equal((at, "019a-c|1"), key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64!")]
    [InlineData("abc")]
    [InlineData("123|")]
    [InlineData("|id")]
    [InlineData("-5|id")]
    [InlineData("99999999999999999999|id")]
    [InlineData("3155378976000000000|id")] // one tick past DateTimeOffset.MaxValue
    public void A_token_this_api_did_not_issue_is_rejected(string text)
    {
        var token = text.Contains(' ', StringComparison.Ordinal) ? text : Base64Url.EncodeToString(Encoding.UTF8.GetBytes(text));
        Assert.False(PageToken.TryDecode(token, out _));
    }
}
