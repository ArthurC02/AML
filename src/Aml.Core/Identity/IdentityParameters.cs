namespace Aml.Core.Identity;

/// <summary>
/// The identity rules' generic thresholds, apart from the logic that reads them; a country's own values are in its
/// profile (<see cref="TaiwanIdentity"/>). The rules name them through their classes' public constants.
/// </summary>
internal static class IdentityParameters
{
    /// <summary>
    /// Birth dates more than this many calendar years apart are a conflict (FULL_DOB_CONFLICT / DOB_CONFLICT, a validated
    /// hard conflict); closer but not equal at the known precision is agreement within tolerance (user, 2026-11-27).
    /// </summary>
    public const int DobToleranceYears = 2;

    // ponytail: 3 values or a span over 2 years is a placeholder cut-off pending calibration.
    public const int ScatteredDobCount = 3;
    public const int ScatteredDobSpanYears = 2;

    // ponytail: minimum plausible age for an attributed adult role; pending business calibration (open question).
    public const int MinimumRoleAge = 14;

    /// <summary>Stage 3 row 3 (strong support) needs HIGH support among at least this many supporting groups.</summary>
    public const int StrongSupportMinimumCount = 2;

    /// <summary>A stated age under this anywhere in the item makes the advisory age hint silent (N 歲, 年僅 N), as does 未滿 N 歲.</summary>
    public const int MinorAge = 18;
}
