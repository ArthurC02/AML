using Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PairedEvidenceRule))]
public sealed class PairedEvidenceRuleTests
{
    private static readonly float Below = MathF.BitDecrement(0.40f);

    public static TheoryData<bool, bool, float, float, bool> Rows => new()
    {
        { true, false, 0f, 0f, true },
        { false, false, 1f, 1f, false },
        { false, true, Below, Below, false },
        { false, true, .4f, Below, true },
        { false, true, Below, .4f, true },
        { false, true, float.NaN, Below, false },
    };

    [Theory]
    [MemberData(nameof(Rows))]
    public void A_label_is_listed_settled_or_paired_with_a_reader_at_40(bool settled, bool paired, float subject, float cast, bool listed) =>
        Assert.Equal(listed, PairedEvidenceRule.Lists(settled, paired, [subject, cast]));

    [Theory]
    [InlineData(true, true, 0, 0)]
    [InlineData(false, false, 0, 0)]
    [InlineData(false, true, .4f, 0)]
    [InlineData(false, true, .39f, 1)]
    public void The_cast_reader_is_asked_only_below_the_subject_readers_bar(bool settled, bool paired, float subject, int castAsked)
    {
        var asked = 0;
        Func<float>[] readers = [() => subject, () => { asked++; return 0f; }];
        PairedEvidenceRule.Lists(settled, paired, readers.Select(r => r()));
        Assert.Equal(castAsked, asked);
    }
}
