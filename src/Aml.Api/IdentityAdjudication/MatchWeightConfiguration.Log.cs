using Aml.Core.IdentityAdjudication.MatchWeights;

namespace Aml.Api.IdentityAdjudication;

// Apart from the reading (MatchWeightConfiguration.cs), which tools/Aml.MatchEval compiles without logging.
internal static partial class MatchWeightConfiguration
{
    public static void LogInForce(ILogger logger, FellegiSunterParameters set)
    {
        if (!logger.IsEnabled(LogLevel.Information)) return;
        var (high, low) = (Threshold(set.MatchAtOrAbove), Threshold(set.NoMatchAtOrBelow));
        InForce(logger, set.Version, high, low);
    }

    private static string Threshold(double? value) => value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "not set";

    [LoggerMessage(Level = LogLevel.Information, Message = "Match weight parameter set {Version}: MATCH at or above {MatchAtOrAbove}, NO_MATCH at or below {NoMatchAtOrBelow}")]
    private static partial void InForce(ILogger logger, string version, string matchAtOrAbove, string noMatchAtOrBelow);
}
