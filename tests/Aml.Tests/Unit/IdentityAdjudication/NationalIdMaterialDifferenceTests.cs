using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.SharedKernel.Normalization.Documents;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>
/// Two Taiwan national IDs at least three positions apart are materially different (identity-rules.md#hard-conflict-gate).
/// The ID as a value: Unit/SharedKernel/TaiwanNationalIdTests. Invented numbers.
/// </summary>
[Unit(typeof(NationalIdComparison))]
public class NationalIdMaterialDifferenceTests
{
    [Theory]
    [InlineData("A123456789", 0, false)]
    [InlineData("A123656789", 1, false)]       // the fifth character's weight 5: a change of 2 keeps the check digit
    [InlineData("A123456798", 2, false)]
    [InlineData("A124556788", 3, true)]
    [InlineData("B234567894", 10, true)]       // 10 + 16+21+24+25+24+21+16+9 = 166: check 4
    public void Positions_apart_and_the_material_difference(string other, int positions, bool material)
    {
        var own = TaiwanNationalId.Read("A123456789")!.Value;
        var read = TaiwanNationalId.Read(other)!.Value;
        Assert.Equal((positions, material), (own.DifferingPositions(read), own.IsMateriallyDifferent(read)));
        Assert.Equal((positions, material), (read.DifferingPositions(own), read.IsMateriallyDifferent(own)));
    }
}
