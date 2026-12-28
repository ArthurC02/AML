using System.Net;
using Aml.Infra.Net;

namespace Aml.Tests.Unit.Host;

[Unit(typeof(UrlGuard))]
public class UrlGuardTests
{
    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("203.0.113.10|192.168.0.1")]
    [InlineData("")]
    public async Task The_production_handler_refuses_to_connect_to_a_private_address(string addresses)
    {
        var resolved = 0;
        var answer = addresses.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(IPAddress.Parse).ToArray();
        using var handler = UrlGuard.Handler((_, _) => { resolved++; return Task.FromResult(answer); });
        Assert.Equal((false, false, false), (handler.UseCookies, handler.UseProxy, handler.AllowAutoRedirect));
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
        var e = await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync("http://intranet.bank.test/", TestContext.Current.CancellationToken));
        Assert.IsType<AddressRefusedException>(e.InnerException);
        Assert.Equal(1, resolved);
    }

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("203.0.113.10", true)]
    [InlineData("100.63.255.255", true)]
    [InlineData("100.128.0.0", true)]
    [InlineData("0.255.255.255", false)]
    [InlineData("10.0.0.0", false)]
    [InlineData("10.255.255.255", false)]
    [InlineData("100.64.0.0", false)]
    [InlineData("100.127.255.255", false)]
    [InlineData("127.0.0.0", false)]
    [InlineData("127.255.255.255", false)]
    [InlineData("172.16.0.0", false)]
    [InlineData("198.18.0.0", false)]
    [InlineData("198.19.255.255", false)]
    [InlineData("198.20.0.1", true)]
    [InlineData("224.0.0.0", false)]
    [InlineData("240.0.0.1", false)]
    [InlineData("::ffff:ffff", false)]
    [InlineData("64:ff9b::", false)]
    [InlineData("64:ff9b::ffff:ffff", false)]
    [InlineData("fc00::", false)]
    [InlineData("fdff:ffff:ffff:ffff:ffff:ffff:ffff:ffff", false)]
    [InlineData("ff00::", false)]
    [InlineData("ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff", false)]
    [InlineData("2606:4700::1111", true)]
    [InlineData("::ffff:0:a00:1", false)]
    [InlineData("100:0:0:1::1", true)]
    [InlineData("::ffff:8.8.8.8", true)]
    [InlineData("64:ff9b::808:808", true)]
    [InlineData("::127.0.0.1", false)]
    [InlineData("169.254.0.0", false)]
    [InlineData("169.254.255.255", false)]
    [InlineData("169.253.255.255", true)]
    [InlineData("169.255.0.0", true)]
    [InlineData("192.168.0.0", false)]
    [InlineData("192.168.255.255", false)]
    [InlineData("192.167.255.255", true)]
    [InlineData("192.169.0.0", true)]
    [InlineData("192.0.0.0", false)]
    [InlineData("192.0.0.255", false)]
    [InlineData("191.255.255.255", true)]
    [InlineData("192.0.1.0", true)]
    [InlineData("192.1.0.0", true)]
    [InlineData("fe80::", false)]
    [InlineData("feff:ffff:ffff:ffff:ffff:ffff:ffff:ffff", false)]
    [InlineData("fe7f:ffff:ffff:ffff:ffff:ffff:ffff:ffff", true)]
    [InlineData("2001::", false)]
    [InlineData("2001:0:ffff:ffff:ffff:ffff:ffff:ffff", false)]
    [InlineData("2000:ffff:ffff:ffff:ffff:ffff:ffff:ffff", true)]
    [InlineData("2001:1::", true)]
    [InlineData("2000::1", true)]
    [InlineData("::ffff:0:0:0", false)]
    [InlineData("::ffff:0:ffff:ffff", false)]
    [InlineData("::fffe:ffff:ffff:ffff", true)]
    [InlineData("::ffff:1:0:0", true)]
    [InlineData("::ffff:100:0:0", true)]
    [InlineData("::ff:0:808:808", true)]
    [InlineData("2606::ffff:0:808:808", true)]
    [InlineData("64:ff9b:1::", false)]
    [InlineData("64:ff9b:1:ffff:ffff:ffff:ffff:ffff", false)]
    [InlineData("64:ff9b:0:ffff:ffff:ffff:ffff:ffff", true)]
    [InlineData("64:ff9b:2::", true)]
    [InlineData("64:ff9b:101::", true)]
    [InlineData("64:ab9b:1::", true)]
    [InlineData("65:ff9b:1::", true)]
    [InlineData("164:ff9b:1::", true)]
    [InlineData("100::", false)]
    [InlineData("100::ffff:ffff:ffff:ffff", false)]
    [InlineData("100:100::", true)]
    [InlineData("200::", true)]
    [InlineData("2001:db8::", false)]
    [InlineData("2001:db8:ffff:ffff:ffff:ffff:ffff:ffff", false)]
    [InlineData("2001:db7:ffff:ffff:ffff:ffff:ffff:ffff", true)]
    [InlineData("2001:db9::", true)]
    [InlineData("2001:cb8::", true)]
    [InlineData("2000:db8::", true)]
    [InlineData("3001:db8::", true)]
    [InlineData("3fff::", false)]
    [InlineData("3fff:fff:ffff:ffff:ffff:ffff:ffff:ffff", false)]
    [InlineData("3ffe:ffff:ffff:ffff:ffff:ffff:ffff:ffff", true)]
    [InlineData("3fff:1000::", true)]
    [InlineData("3ff0::", true)]
    [InlineData("2002::", false)]
    [InlineData("2002:ffff:ffff:ffff:ffff:ffff:ffff:ffff", false)]
    [InlineData("2001:ffff:ffff:ffff:ffff:ffff:ffff:ffff", true)]
    [InlineData("2003::", true)]
    public void Address_classes_beyond_the_guard_rows(string address, bool isPublic) =>
        Assert.Equal(isPublic, UrlGuard.IsPublic(IPAddress.Parse(address)));
}
