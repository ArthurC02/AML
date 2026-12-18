using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Tests.Unit.PartiesAndLists;

/// <summary>The list flags of a Profile's rows merged (extraction-and-normalization.md) on minimal synthetic data.</summary>
[Unit(typeof(ListFlags))]
public class ListFlagsTests
{
    [Theory]                                // two rows of one Profile, merged flag by flag, in either order
    [InlineData(FlagValue.Yes, FlagValue.Yes, FlagValue.Yes)]
    [InlineData(FlagValue.Yes, FlagValue.No, FlagValue.Yes)]
    [InlineData(FlagValue.Yes, FlagValue.Unparseable, FlagValue.Yes)]
    [InlineData(FlagValue.Yes, FlagValue.Missing, FlagValue.Yes)]
    [InlineData(FlagValue.Unparseable, FlagValue.Unparseable, FlagValue.Unparseable)]
    [InlineData(FlagValue.Unparseable, FlagValue.No, FlagValue.Unparseable)]
    [InlineData(FlagValue.Unparseable, FlagValue.Missing, FlagValue.Unparseable)]
    [InlineData(FlagValue.No, FlagValue.No, FlagValue.No)]
    [InlineData(FlagValue.No, FlagValue.Missing, FlagValue.No)]
    [InlineData(FlagValue.Missing, FlagValue.Missing, FlagValue.Missing)]
    public void Merged_rows_take_yes_then_unparseable_then_no_then_missing(FlagValue a, FlagValue b, FlagValue expected)
    {
        foreach (var (x, y) in new[] { (a, b), (b, a) })
            Assert.Equal(new ListFlags(expected, expected, expected, expected), ListFlags.Merge([new(x, x, x, x), new(y, y, y, y)]));
    }

    [Fact]
    public void Merge_keeps_each_flag_separate() =>
        Assert.Equal(new ListFlags(FlagValue.Yes, FlagValue.Unparseable, FlagValue.No, FlagValue.Missing),
            ListFlags.Merge([new(FlagValue.Yes, FlagValue.No, FlagValue.Missing, FlagValue.Missing), new(FlagValue.No, FlagValue.Unparseable, FlagValue.No, FlagValue.Missing)]));
}
