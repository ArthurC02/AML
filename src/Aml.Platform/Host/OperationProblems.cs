using Aml.Hosting.Host;

namespace Aml.Platform.Host;

/// <summary>The problem statuses an operation declares, those of platform-contract.md#problem-statuses.</summary>
internal static class OperationProblems
{
    /// <summary>With 400, a query string's on every operation, and 500.</summary>
    public static RouteHandlerBuilder ProducesOwnProblems(this RouteHandlerBuilder operation, params int[] own) =>
        operation.ProducesProblems([.. own.Concat([StatusCodes.Status400BadRequest, StatusCodes.Status500InternalServerError]).Order()]);

    /// <summary>With those of reading a body too: too slow, too large, not JSON.</summary>
    public static RouteHandlerBuilder ProducesBodyProblems(this RouteHandlerBuilder operation, params int[] own) =>
        operation.ProducesOwnProblems([.. own, StatusCodes.Status408RequestTimeout, StatusCodes.Status413PayloadTooLarge, StatusCodes.Status415UnsupportedMediaType]);
}
