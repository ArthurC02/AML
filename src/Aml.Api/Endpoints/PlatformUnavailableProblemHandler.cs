using Aml.Core.Screening;
using Aml.Services;
using Microsoft.AspNetCore.Diagnostics;

namespace Aml.Api.Endpoints;

/// <summary>
/// The public-data platform could not read a Case's attached news or answer for a received page
/// (<see cref="PlatformUnavailableException"/>) on any endpoint: 503 PLATFORM_UNAVAILABLE, nothing analysed or queued by this
/// host and no revision written; counted in aml.platform.unavailable. Not an unexpected failure of this host.
/// </summary>
internal sealed class PlatformUnavailableProblemHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not PlatformUnavailableException) return false;
        AmlTelemetry.PlatformUnavailable.Add(1);
        await Problems.PlatformUnavailable().ExecuteAsync(httpContext);
        return true;
    }
}
