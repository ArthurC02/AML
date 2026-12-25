using System.Net.Http.Headers;
using Aml.Core.SharedKernel;

namespace Aml.Infra.Platform;

/// <summary>Every call to the platform carries this host's service identity (platform-contract.md#operating-it), which names no user,
/// Case or person. Without a token nothing is sent and the platform is unavailable; <paramref name="failed"/> is told why, since
/// the platform itself may be well.</summary>
public sealed class PlatformIdentity(Func<CancellationToken, Task<string>> token, Action<string> failed) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(cancellationToken).ConfigureAwait(false));
        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        try
        {
            return await token(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            failed(e.Message);
            throw new PlatformUnavailableException("No identity token for the platform could be obtained.", e);
        }
    }
}
