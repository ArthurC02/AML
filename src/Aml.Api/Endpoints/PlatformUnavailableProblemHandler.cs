using Aml.Core.SharedKernel;
using Aml.Services.Host;
using Microsoft.AspNetCore.Diagnostics;

namespace Aml.Api.Endpoints;

/// <summary>Not an unexpected failure of this host: nothing analysed or queued, no revision written.</summary>
internal sealed class PlatformUnavailableProblemHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not PlatformUnavailableException) return false;
        PlatformTelemetry.PlatformUnavailable.Add(1);
        await Problems.PlatformUnavailable().ExecuteAsync(httpContext);
        return true;
    }
}
