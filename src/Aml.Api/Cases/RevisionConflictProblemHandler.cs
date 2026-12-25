using Aml.Services.Cases;
using Microsoft.AspNetCore.Diagnostics;

namespace Aml.Api.Cases;

internal sealed class RevisionConflictProblemHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not RevisionConflictException) return false;
        await CaseProblems.RevisionConflict().ExecuteAsync(httpContext);
        return true;
    }
}
