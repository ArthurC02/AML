using System.Net;
using System.Net.Sockets;
using Aml.Core.PublicTextReading.Documents;

namespace Aml.Infra.Net;

public static class UrlGuard
{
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

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => IsPublicV4(address.GetAddressBytes()),
            AddressFamily.InterNetworkV6 => IsPublicV6(address.GetAddressBytes()),
            _ => false,
        };
    }

    private static bool IsPublicV4(byte[] b) =>
        !(b[0] is 0 or 10 or 127 or >= 224
            || b[0] == 100 && (b[1] & 0xC0) == 64
            || b[0] == 169 && b[1] == 254
            || b[0] == 172 && (b[1] & 0xF0) == 16
            || b[0] == 192 && b[1] == 168
            || b[0] == 192 && b[1] == 0 && b[2] == 0
            || b[0] == 198 && (b[1] & 0xFE) == 18);

    private static bool IsPublicV6(byte[] b)
    {
        if (b[0] == 0x00 && b.AsSpan(1, 11).IndexOfAnyExcept((byte)0) < 0) return false;
        if (b[0] == 0xFF) return false;
        if (b[0] == 0xFE && (b[1] & 0x80) == 0x80) return false;
        if ((b[0] & 0xFE) == 0xFC) return false;
        if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0 && b[3] == 0) return false;
        if (b.AsSpan(0, 8).IndexOfAnyExcept((byte)0) < 0 && b[8] == 0xFF && b[9] == 0xFF && b[10] == 0 && b[11] == 0) return false;
        if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B && b[4] == 0x00 && b[5] == 0x01) return false;
        if (b[0] == 0x01 && b[1] == 0x00 && b.AsSpan(2, 6).IndexOfAnyExcept((byte)0) < 0) return false;
        if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8 || b[0] == 0x3F && b[1] == 0xFF && (b[2] & 0xF0) == 0) return false;
        if (b.AsSpan(0, 12).SequenceEqual(Nat64)) return IsPublicV4(b[12..]);
        if (b[0] == 0x20 && b[1] == 0x02) return IsPublicV4(b[2..6]);
        return true;
    }

    private static readonly byte[] Nat64 = [0x00, 0x64, 0xFF, 0x9B, 0, 0, 0, 0, 0, 0, 0, 0];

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
