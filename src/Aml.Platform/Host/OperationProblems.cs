using Aml.Hosting.Host;

namespace Aml.Platform.Host;

internal static class OperationProblems
{
    public static RouteHandlerBuilder ProducesOwnProblems(this RouteHandlerBuilder operation, params int[] own) =>
        operation.ProducesProblems([.. own.Concat([StatusCodes.Status400BadRequest, StatusCodes.Status403Forbidden, StatusCodes.Status500InternalServerError]).Order()]);

    public static RouteHandlerBuilder ProducesBodyProblems(this RouteHandlerBuilder operation, params int[] own) =>
        operation.ProducesOwnProblems([.. own, StatusCodes.Status408RequestTimeout, StatusCodes.Status413PayloadTooLarge, StatusCodes.Status415UnsupportedMediaType]);
}
