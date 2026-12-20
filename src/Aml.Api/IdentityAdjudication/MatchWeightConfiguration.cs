using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Infra.IdentityAdjudication.MatchWeights;

namespace Aml.Api.IdentityAdjudication;

/// <summary>identity-adjudication.md#calibration-weight. A file that cannot be read or is not a valid set stops the start,
/// so a mistake cannot leave the default silently in force.</summary>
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
        // The lineage names the set by its version: a supplied set must not pass for any default set, current or earlier.
        if (read.Version == FellegiSunterParameters.Default.Version)
            throw new InvalidOperationException($"{Key} ('{path}'): the version '{read.Version}' is the default set's; a supplied set needs a version of its own.");
        if (FellegiSunterParameters.EarlierDefaultVersions.Contains(read.Version))
            throw new InvalidOperationException($"{Key} ('{path}'): the version '{read.Version}' was an earlier default set's; a supplied set needs a version of its own.");
        return read;
    }
}
