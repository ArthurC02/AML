using Aml.Services;
using Microsoft.AspNetCore.Diagnostics;

namespace Aml.Api.Endpoints;

/// <summary>
/// A list search that met a list still being imported (<see cref="ListChangingException"/>) on any endpoint: 503 LIST_CHANGING
/// with Retry-After, the expected answer during an import, not an unexpected failure.
/// </summary>
internal sealed class ListChangingProblemHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not ListChangingException) return false;
        httpContext.Response.Headers.RetryAfter = "1";
        await Problems.ListChanging().ExecuteAsync(httpContext);
        return true;
    }
}
