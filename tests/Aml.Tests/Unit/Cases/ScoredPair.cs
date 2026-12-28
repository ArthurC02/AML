using System.Globalization;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Unit.Cases;

internal static class ScoredPair
{
    public static readonly Dictionary<string, Evidence> Named = new()
    {
        ["DocAgree"] = new(EvidenceGroup.Document, Direction.Support, Exact, Strength.Unique),
        ["DocConflict"] = new(EvidenceGroup.Document, Direction.Conflict, Conflict, Strength.None, ReasonCodes.DocumentIdentityConflict),
        ["DocNationalId"] = new(EvidenceGroup.Document, Direction.Conflict, Conflict, Strength.None, ReasonCodes.NationalIdConflict),
        ["DocMissing"] = new(EvidenceGroup.Document, Direction.Neutral, ProfileMissing),
        ["DobDay"] = new(EvidenceGroup.DateOfBirth, Direction.Support, Exact, Strength.High),
        ["DobMonth"] = new(EvidenceGroup.DateOfBirth, Direction.Support, Partial, Strength.Medium),
        ["DobYear"] = new(EvidenceGroup.DateOfBirth, Direction.Support, Partial, Strength.Low, ReasonCodes.BirthYearMatchFullDateNotComparable),
        ["DobTolerance"] = new(EvidenceGroup.DateOfBirth, Direction.Support, Partial, Strength.Low, ReasonCodes.DobAgreesWithinTolerance),
        ["DobFullConflict"] = new(EvidenceGroup.DateOfBirth, Direction.Conflict, Conflict, Strength.None, ReasonCodes.FullDobConflict),
        ["DobCalendarPattern"] = new(EvidenceGroup.DateOfBirth, Direction.Neutral, Uncertain, Strength.None, ReasonCodes.DobCalendarYearPattern),
        ["AddrHouse"] = new(EvidenceGroup.Address, Direction.Support, Exact, Strength.Medium),
        ["AddrDistrict"] = new(EvidenceGroup.Address, Direction.Support, Partial, Strength.Low),
        ["AddrSoft"] = new(EvidenceGroup.Address, Direction.Neutral, Uncertain, Strength.None, EvidenceDetails.SoftDifference),
        ["AddrMissing"] = new(EvidenceGroup.Address, Direction.Neutral, SubjectMissing),
        ["Employer"] = new(EvidenceGroup.Employment, Direction.Support, Exact, Strength.Medium, EvidenceDetails.SameOrganizationSamePeriod),
        ["Company"] = new(EvidenceGroup.CompanyAssociation, Direction.Support, Exact, Strength.Low),
        ["Relative"] = new(EvidenceGroup.Relationship, Direction.Support, Exact, Strength.Medium),
        ["OtherId"] = new(EvidenceGroup.OtherIdentifier, Direction.Support, Exact, Strength.Low, EvidenceDetails.SameIdentifierNatureUnconfirmed),
        ["EntityId"] = new(EvidenceGroup.EntityIdentifier, Direction.Support, Exact, Strength.Unique),
        ["AgeDiff"] = new(EvidenceGroup.StatedAge, Direction.Conflict, Conflict, Strength.None, ReasonCodes.AgeDifferenceAtReport),
        ["NewsDobDiff"] = new(EvidenceGroup.StatedBirthDate, Direction.Conflict, Conflict, Strength.None, ReasonCodes.NewsBirthDateDifference),
        ["NewsDobFull"] = new(EvidenceGroup.StatedBirthDate, Direction.Support, Exact, Strength.Medium, ReasonCodes.NewsBirthDateAgrees, Sources: ["DJ:1#news"]),
        ["NewsDobYear"] = new(EvidenceGroup.StatedBirthDate, Direction.Support, Partial, Strength.Low, ReasonCodes.NewsBirthDateAgrees),
        ["NewsGenderDiff"] = new(EvidenceGroup.StatedGender, Direction.Conflict, Conflict, Strength.None, ReasonCodes.NewsGenderDifference),
        ["GenderMissing"] = new(EvidenceGroup.Gender, Direction.Prerequisite, SubjectMissing),
        ["GenderConflict"] = new(EvidenceGroup.Gender, Direction.Prerequisite, Conflict, Strength.None, ReasonCodes.GenderConflict),
        ["NameNative"] = new(EvidenceGroup.Name, Direction.Prerequisite, Exact, Strength.None, ReasonCodes.NativeNameConflict),
        ["NameNativeOrder"] = new(EvidenceGroup.Name, Direction.Prerequisite, Exact, Strength.None, "NAME_ORDER_VARIANT；" + ReasonCodes.NativeNameConflict),
    };

    public static IdentityResult Pair(string[] evidence, string? hard = null, IdentityDecision decision = IdentityDecision.Review, params string[] reasons)
    {
        var e = new[] { EvidenceGroup.Name, EvidenceGroup.Gender, EvidenceGroup.Nationality }
            .ToDictionary(g => g, g => new Evidence(g, Direction.Prerequisite, Exact));
        foreach (var name in evidence) e[Named[name].Group] = Named[name];
        return new IdentityResult(e, hard, null, decision, reasons);
    }

    public static decimal D(string s) => decimal.Parse(s, CultureInfo.InvariantCulture);

    public static ScoreItem Row(IdentityScore s, EvidenceGroup g) => Assert.Single(s.Items, i => i.Of == EnumCodes.Code(g));
}
