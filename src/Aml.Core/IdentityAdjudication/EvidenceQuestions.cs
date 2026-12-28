using System.Diagnostics.CodeAnalysis;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication;

internal static class EvidenceQuestions
{
    internal static bool IsUnsettled(this Evidence? evidence) =>
        evidence?.Status is ComparisonStatus.Conflict or ComparisonStatus.Uncertain
        && evidence.Detail is not (EvidenceDetails.NotComparable or EvidenceDetails.SameOrganizationPossiblePeriod);

    internal static bool AgreesByReadingOnly(this Evidence name) => name.Detail == Findings.RomanizationVariant;

    internal static bool HasNoCommonScript(this Evidence name) => name.Detail == EvidenceDetails.NotComparableCrossScript;

    internal static bool AgreesWithinTolerance(this Evidence birth) => birth.Detail == ReasonCodes.DobAgreesWithinTolerance;

    internal static bool DiffersFromTheNotes([NotNullWhen(true)] this Evidence? birth) => birth?.Detail == ReasonCodes.NotesBirthDateConflict;

    internal static bool IsAYearConversionApart([NotNullWhen(true)] this Evidence? birth) => birth?.Detail == ReasonCodes.DobCalendarYearPattern;

    internal static bool AgreesWithOneOfScatteredDates(this Evidence birth) => birth.Detail == Findings.ProfileMultipleDob;

    internal static bool DisagreesWithTheProfile(this Evidence stated) => stated is
    {
        Group: EvidenceGroup.StatedBirthDate or EvidenceGroup.StatedGender,
        Status: ComparisonStatus.Uncertain,
        Detail: ReasonCodes.NewsBirthDateDifference or ReasonCodes.NewsGenderDifference,
    };

    internal static bool IsImplausibleAgeAtDocument(this Evidence temporal) => temporal.Detail == ReasonCodes.AgeImplausibleAtDocument;

    internal static bool NamesTheSameSeniorManager(this Evidence relationship) => relationship.Detail == EvidenceDetails.SameNamedSeniorManager;

    internal static bool IsTheSameShip(this Evidence identifier) => identifier.Detail == EvidenceDetails.SameImoNumber;
}
