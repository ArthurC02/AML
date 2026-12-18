using Aml.Core.PublicTextReading.NewsModels.Owners;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.Unit.PublicTextReading.OwnerInputs;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>What the owner model's scores keep (watchlist-and-adverse-information.md#owners).</summary>
[Unit(typeof(OwnerVote))]
public sealed class OwnerVoteTests
{
    private static SubjectOptions[] Options(double listed, bool target = true, bool active = true)
    {
        var who = Subjects(Suspect("張文華", (NewsEventType.Fine, listed)))[0];
        var x = Enumerable.Range(0, 26).Select(k => k == Label("Fine") && active ? new float[122] : []).ToArray();
        return [new(who, target, target ? x : [], target ? [.. x.Select(r => r.Length > 0)] : [])];
    }

    // The score is a float and the bars are doubles: .70f lies below .70 and keeps nothing unlisted.
    [Theory]
    [InlineData(.5, .14f, false, false)]
    [InlineData(.5, .15f, true, false)]
    [InlineData(.5, .69f, true, true)]
    [InlineData(.5, .70f, true, true)]
    [InlineData(0, .14f, false, false)]
    [InlineData(0, .15f, false, false)]
    [InlineData(0, .69f, false, true)]
    [InlineData(0, .70f, false, true)]
    [InlineData(0, .70000005f, true, true)]
    [InlineData(0, .40f, false, true)]
    [InlineData(0, .39999998f, false, false)]
    public void A_listed_label_is_kept_at_15_an_unlisted_one_at_70_and_confident_at_40(double listed, float score, bool kept, bool confident)
    {
        Assert.Equal((.39999998f, .70000005f), (MathF.BitDecrement(.40f), MathF.BitIncrement(.70f)));
        var models = new FakeEventEvidence { OnOwner = (_, n) => [.. Enumerable.Repeat(score, n)] };

        var vote = OwnerVote.Of(Options(listed), models)!;

        Assert.Equal((kept, confident), (vote.Kept[0].Contains("Fine"), vote.Confident[0].Contains("Fine")));
        Assert.Equal(score, vote.Scores[(0, Label("Fine"))]);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void A_subject_not_targeted_or_a_label_not_active_keeps_what_the_reading_listed(bool target, bool active)
    {
        var models = new FakeEventEvidence();

        var vote = OwnerVote.Of(Options(.5, target, active), models)!;

        Assert.Equal(["Fine"], vote.Kept[0]);
        Assert.Empty(vote.Confident[0]);
        Assert.Equal(0, models.CallsTo("Owner"));
    }

    [Fact]
    public void Scores_not_one_a_row_leave_no_vote() =>
        Assert.Null(OwnerVote.Of(Options(.5), new FakeEventEvidence { OnOwner = (_, _) => [.5f, .5f] }));
}
