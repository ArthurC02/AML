using Aml.Core.SharedKernel;
using Aml.Hosting.Host;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Platform.Host;

internal static class CallerChecks
{
    public static void UseCallerChecks(this WebApplication app)
    {
        var callers = app.Services.GetRequiredService<Callers>();
        app.Use((context, next) =>
        {
            if (context.GetEndpoint()?.Metadata.GetMetadata<IEndpointNameMetadata>() is not { EndpointName: var operation }) return next(context);
            var caller = callers.OfAccount(context.Request.Caller());
            context.Features.Set(caller);
            context.Features.Set(new RequestUse { Caller = caller?.Name, Units = 0 });
            return caller?.Rights.Operations.Contains(operation) == true ? next(context) : NotAllowed().ExecuteAsync(context);
        });
    }

    public static ProblemHttpResult? TextRefused(HttpRequest http, bool? includeText) =>
        includeText == true && http.HttpContext.Features.Get<Caller>() is { Rights.PageText: false } ? NotAllowed() : null;

    private static ProblemHttpResult NotAllowed() => new CodedProblem(StatusCodes.Status403Forbidden, ProblemCodes.CallerNotAllowed,
        "This caller is not known here, or has no right to this operation or to the documents' texts.",
        "Ask the platform's operator for the right; the same request is refused until it is given.").With(new { problem = ProblemCodes.CallerNotAllowed });
}
