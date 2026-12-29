using System.Net;
using System.Net.Sockets;
using Aml.Core.PublicTextReading.Documents;

namespace Aml.Infra.Net;

public static class UrlGuard
{
    private static readonly IPNetwork Nat64 = IPNetwork.Parse("64:ff9b::/96"), SixToFour = IPNetwork.Parse("2002::/16");

    private static readonly IPNetwork[] NotPublic =
    [
        .. new[]
        {
            "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24", "192.168.0.0/16", "198.18.0.0/15", "224.0.0.0/3",
            "::/96", "::ffff:0:0:0/96", "64:ff9b:1::/48", "100::/64", "2001::/32", "2001:db8::/32", "3fff::/20", "fc00::/7", "fe80::/9", "ff00::/8",
        }.Select(network => IPNetwork.Parse(network)),
    ];

    public static async Task<string?> RefusalAsync(Uri url, Func<string, CancellationToken, Task<IPAddress[]>> resolve, CancellationToken ct)
    {
        if (PageUrl.Broken(url) is not null) return DocumentProblems.UrlNotAllowed;
        IPAddress[] addresses;
        try
        {
            addresses = await AddressesAsync(url.DnsSafeHost, resolve, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
            addresses = [];
        }
        if (addresses.Length == 0) return DocumentProblems.Unreachable;
        return addresses.All(IsPublic) ? null : DocumentProblems.UrlNotAllowed;
    }

    private static async Task<IPAddress[]> AddressesAsync(string host, Func<string, CancellationToken, Task<IPAddress[]>> resolve, CancellationToken ct) =>
        IPAddress.TryParse(host, out var literal) ? [literal] : await resolve(host, ct).ConfigureAwait(false);

    public static bool IsPublic(IPAddress address) => address switch
    {
        { IsIPv4MappedToIPv6: true } => IsPublic(address.MapToIPv4()),
        _ when Nat64.Contains(address) => IsPublic(new IPAddress(address.GetAddressBytes()[12..])),
        _ when SixToFour.Contains(address) => IsPublic(new IPAddress(address.GetAddressBytes()[2..6])),
        _ => !NotPublic.Any(network => network.Contains(address)),
    };

    public static SocketsHttpHandler Handler(Func<string, CancellationToken, Task<IPAddress[]>> resolve) => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ConnectCallback = async (context, ct) =>
        {
            var addresses = await AddressesAsync(context.DnsEndPoint.Host, resolve, ct).ConfigureAwait(false);
            if (addresses.Length == 0 || !addresses.All(IsPublic)) throw new AddressRefusedException();
            return await ConnectAsync(addresses, context.DnsEndPoint.Port, ct).ConfigureAwait(false);
        },
    };

    private static async Task<Stream> ConnectAsync(IPAddress[] addresses, int port, CancellationToken ct)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, port, ct).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

public sealed class AddressRefusedException : Exception
{
    public AddressRefusedException() : base("The host resolves to an address that is not public.") { }
}
