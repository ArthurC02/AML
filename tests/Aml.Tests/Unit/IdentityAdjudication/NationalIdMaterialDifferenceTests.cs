using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.SharedKernel.Normalization.Documents;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(NationalIdComparison))]
public class NationalIdMaterialDifferenceTests
{
    [Theory]
    [InlineData("A123456789", 0, false)]
    [InlineData("A123656789", 1, false)]
    [InlineData("A123456798", 2, false)]
    [InlineData("A124556788", 3, true)]
    [InlineData("B234567894", 10, true)]
    public void Positions_apart_and_the_material_difference(string other, int positions, bool material)
    {
        var own = TaiwanNationalId.Read("A123456789")!.Value;
        var read = TaiwanNationalId.Read(other)!.Value;
        Assert.Equal((positions, material), (own.DifferingPositions(read), own.IsMateriallyDifferent(read)));
        Assert.Equal((positions, material), (read.DifferingPositions(own), read.IsMateriallyDifferent(own)));
    }
}
