using Aml.Core.Identity;

namespace Aml.Api;

// The host's start-up log line, apart from the reading above, which tools/Aml.MatchEval compiles without logging.
internal static partial class MatchWeightConfiguration
{
    /// <summary>
    /// The start-up log line: the version in force and whether each threshold is set, with its value. A file written before
    /// the default had thresholds inherits them, so this line shows that such a file now concludes.
    /// </summary>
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
