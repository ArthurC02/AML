using Aml.Hosting.Host;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Api.PartiesAndLists;

internal static class ListProblems
{
    public const string ListChangingCode = "LIST_CHANGING";

    public static ProblemHttpResult ListChanging() =>
        new CodedProblem(StatusCodes.Status503ServiceUnavailable, ListChangingCode, "The list database is being imported and changed on every read of the list search.",
            "Send the same request again after the seconds in Retry-After; the request need not change.").With(new { problem = ListChangingCode });

    public static ProblemHttpResult? Top(int? top) => top is < 1 or > ProfilesEndpoints.MaxTop
        ? ProblemResponses.Invalid($"top must be 1 to {ProfilesEndpoints.MaxTop}.", $"Send a top from 1 to {ProfilesEndpoints.MaxTop}, or leave it out for {ProfilesEndpoints.DefaultTop}.", new { parameter = "top" })
        : null;
}
