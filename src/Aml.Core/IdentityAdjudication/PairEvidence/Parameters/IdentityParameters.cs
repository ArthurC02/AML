namespace Aml.Core.IdentityAdjudication.PairEvidence.Parameters;

/// <summary>Generic thresholds; a country's own values are in its profile (<see cref="TaiwanIdentity"/>).</summary>
internal static class IdentityParameters
{
    /// <summary>Birth dates more than this many calendar years apart conflict; closer is agreement within tolerance (user, 2026-11-27).</summary>
    public const int DobToleranceYears = 2;

    // ponytail: 3 values or a span over 2 years is a placeholder cut-off pending calibration.
    public const int ScatteredDobCount = 3;
    public const int ScatteredDobSpanYears = 2;

    // ponytail: minimum plausible age for an attributed adult role; pending business calibration (open question).
    public const int MinimumRoleAge = 14;

    public const int StrongSupportMinimumCount = 2;
}
