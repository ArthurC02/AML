namespace Aml.Core.IdentityAdjudication;

public static class Stage3Rows
{
    public const int Conflict = 1;
    public const int UniqueIdentifier = 2;
    public const int StrongSupport = 3;
    public const int ConsistentAtPrecision = 4;
    public const int PartialSupport = 5;
    public const int NoSupport = 6;

    public static bool IsDecidedBySupport(int? row) => row is >= UniqueIdentifier and <= PartialSupport;

    internal static bool IsWithoutSupport(int? row) => row == NoSupport;

    internal static string? CodeOf(int row) => row switch
    {
        UniqueIdentifier => ReasonCodes.UniqueIdentifierAgreement,
        StrongSupport => ReasonCodes.StrongSupportCombination,
        ConsistentAtPrecision => ReasonCodes.ConsistentAtAvailablePrecision,
        PartialSupport => ReasonCodes.PartialSupportOnly,
        NoSupport => ReasonCodes.NoNonPrerequisiteSupport,
        _ => null,
    };

    internal static bool IsDecidedBy(int? row, string code) => row == Conflict || row is { } r && CodeOf(r) == code;

    internal static bool Exists(int? row) => row is >= Conflict and <= NoSupport;

    internal static bool IsProbableMatch(int? row) => row is >= UniqueIdentifier and <= ConsistentAtPrecision;

    internal static bool IsStrong(int? row) => row is UniqueIdentifier or StrongSupport;
}
