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
    [InlineData("0.255.255.255", false)]
    [InlineData("10.255.255.255", false)]
    [InlineData("100.127.255.255", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("192.0.0.1", false)]
    [InlineData("192.168.0.1", false)]
    [InlineData("198.19.255.255", false)]
    [InlineData("224.0.0.0", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:0:a00:1", false)]
    [InlineData("64:ff9b:1::1", false)]
    [InlineData("100::1", false)]
    [InlineData("2001::1", false)]
    [InlineData("2001:db8::1", false)]
    [InlineData("3fff:fff::1", false)]
    [InlineData("fdff::1", false)]
    [InlineData("feff::1", false)]
    [InlineData("ff02::1", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("100.128.0.0", true)]
    [InlineData("172.32.0.0", true)]
    [InlineData("198.20.0.0", true)]
    [InlineData("203.0.113.10", true)]
    [InlineData("223.255.255.255", true)]
    [InlineData("100:0:0:1::1", true)]
    [InlineData("2606:4700::1111", true)]
    [InlineData("3fff:1000::", true)]
    public void An_address_in_no_special_network_is_public(string address, bool isPublic) =>
        Assert.Equal(isPublic, UrlGuard.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("::ffff:8.8.8.8", true)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("64:ff9b::808:808", true)]
    [InlineData("64:ff9b::a00:1", false)]
    [InlineData("2002:808:808::", true)]
    [InlineData("2002:a00:1::", false)]
    public void An_IPv6_address_that_carries_an_IPv4_one_is_judged_as_that_one(string address, bool isPublic) =>
        Assert.Equal(isPublic, UrlGuard.IsPublic(IPAddress.Parse(address)));
}
