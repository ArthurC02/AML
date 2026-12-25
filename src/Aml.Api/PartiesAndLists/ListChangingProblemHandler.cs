using Aml.Services.PartiesAndLists;
using Microsoft.AspNetCore.Diagnostics;

namespace Aml.Api.PartiesAndLists;

internal sealed class ListChangingProblemHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not ListChangingException) return false;
        httpContext.Response.Headers.RetryAfter = "1";
        await ListProblems.ListChanging().ExecuteAsync(httpContext);
        return true;
    }
}
