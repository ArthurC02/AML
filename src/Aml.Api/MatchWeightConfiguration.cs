using Aml.Core.Identity;

namespace Aml.Api;

/// <summary>
/// The match weight's parameter set (docs/feature/identity-adjudication.md#calibration-weight): Identity:FellegiSunterParameters,
/// the path of a JSON file, replaces the embedded default set at startup. A file that cannot be read or is not a valid set
/// stops the startup, so a mistake cannot leave the default silently in force.
/// </summary>
internal static partial class MatchWeightConfiguration
{
    public const string Key = "Identity:FellegiSunterParameters";

    public static FellegiSunterParameters Read(IConfiguration configuration)
    {
        if (configuration[Key] is not { Length: > 0 } path) return FellegiSunterParameters.Default;
        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new InvalidOperationException($"{Key}: the file '{path}' cannot be read: {ex.Message}", ex);
        }
        FellegiSunterParameters read;
        try
        {
            read = FellegiSunterParameters.FromJson(json);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"{Key} ('{path}'): {ex.Message}", ex);
        }
        // The lineage names the set in force by its version: a supplied set must not pass for the embedded default, nor for
        // an earlier one that stored revisions name.
        if (read.Version == FellegiSunterParameters.Default.Version)
            throw new InvalidOperationException($"{Key} ('{path}'): the version '{read.Version}' is the embedded default's; a supplied set needs a version of its own.");
        if (FellegiSunterParameters.EarlierDefaultVersions.Contains(read.Version))
            throw new InvalidOperationException($"{Key} ('{path}'): the version '{read.Version}' was an earlier embedded default's; a supplied set needs a version of its own.");
        return read;
    }
}
