using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Infra.IdentityAdjudication.MatchWeights;

namespace Aml.Api.IdentityAdjudication;

internal static partial class MatchWeightConfiguration
{
    public const string Key = "Identity:FellegiSunterParameters";

    public static FellegiSunterParameters Read(IConfiguration configuration)
    {
        if (configuration[Key] is not { Length: > 0 } path) return FellegiSunterParameters.Default;
        var read = Parse(path, ReadFile(path));
        if (read.Version == FellegiSunterParameters.Default.Version)
            throw new InvalidOperationException($"{Key} ('{path}'): the version '{read.Version}' is the default set's; a supplied set needs a version of its own.");
        if (FellegiSunterParameters.EarlierDefaultVersions.Contains(read.Version))
            throw new InvalidOperationException($"{Key} ('{path}'): the version '{read.Version}' was an earlier default set's; a supplied set needs a version of its own.");
        return read;
    }

    private static string ReadFile(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new InvalidOperationException($"{Key}: the file '{path}' cannot be read: {ex.Message}", ex);
        }
    }

    private static FellegiSunterParameters Parse(string path, string json)
    {
        try
        {
            return FellegiSunterParameters.FromJson(json);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"{Key} ('{path}'): {ex.Message}", ex);
        }
    }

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
