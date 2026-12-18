using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>The evidence of an other identifier (extraction-and-normalization.md) on minimal synthetic data.</summary>
[Unit(typeof(EvidenceBuilder))]
public class OtherIdentifierEvidenceTests
{
    [Fact]
    public void Same_other_identifier_is_low_support_and_a_different_one_never_conflicts()
    {
        var same = EvidenceBuilder.OtherIdentifierEvidence("B123456780", [new OtherIdentifier("Reference", "B123456780")]);
        Assert.Equal((Direction.Support, Strength.Low), (same!.Direction, same.Strength));
        var other = EvidenceBuilder.OtherIdentifierEvidence("B123456780", [new OtherIdentifier("Reference", "C999999999")]);
        Assert.Equal((Direction.Neutral, ComparisonStatus.Uncertain), (other!.Direction, other.Status));
        Assert.Equal(ComparisonStatus.ProfileMissing, EvidenceBuilder.OtherIdentifierEvidence("B123456780", [])!.Status);
        Assert.Null(EvidenceBuilder.OtherIdentifierEvidence(null, []));
    }

    // A placeholder written as a number (one digit repeated, a plain run) agrees with nothing, even with itself.
    [Theory]
    [InlineData("B123456780", "B123456780", Direction.Support)]
    [InlineData("0000000", "0000000", Direction.Neutral)]
    [InlineData("R1111111", "R1111111", Direction.Neutral)]
    [InlineData("1234567", "1234567", Direction.Neutral)]
    [InlineData("ABCD1", "ABCD1", Direction.Support)]
    public void A_placeholder_number_never_supports(string subject, string profile, Direction direction) =>
        Assert.Equal(direction, EvidenceBuilder.OtherIdentifierEvidence(subject, [new OtherIdentifier("Reference", profile)])!.Direction);
}
