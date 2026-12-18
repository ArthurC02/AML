using Aml.Core.PublicTextReading.NewsModels.Owners;
using static Aml.Tests.Unit.PublicTextReading.OwnerInputs;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>An event shared along a list of names (watchlist-and-adverse-information.md#owners).</summary>
[Unit(typeof(SharedListEvents))]
public sealed class SharedListEventsTests
{
    private const string Text = "張文華、李大明遭羈押，王小明到庭。";

    private static HashSet<string>[]? Core(string[][] kept, string[][] confident, params (string Mention, string Word, string Label, float P)[] answers)
    {
        var options = Subjects(Suspect("張文華"), Suspect("李大明"), Suspect("王小明")).Select(s => new SubjectOptions(s, true, [], [])).ToArray();
        var vote = new OwnerVote([.. kept.Select(k => k.ToHashSet())], [.. confident.Select(k => k.ToHashSet())], []);
        return SharedListEvents.Of(Text, options, vote, new FakeNewsModel(new Dictionary<string, string>(), answers), (_, _) => true);
    }

    [Fact]
    public void A_label_the_listed_partner_kept_and_the_local_scope_gives_is_shared()
    {
        var core = Core([[], ["Detention"], []], [[], [], []], ("張文華", "羈押", "Detention", .9f), ("李大明", "羈押", "Detention", .9f))!;

        Assert.Equal([["Detention"], ["Detention"], []], core.Select(c => c.Order().ToArray()));
    }

    [Theory]
    [InlineData(.9f, .39f)]   // the partner's own scope does not give it
    [InlineData(.39f, .9f)]   // the target's local scope does not give it
    public void Nothing_is_shared_unless_both_listed_names_scopes_give_it(float target, float partner)
    {
        var core = Core([[], ["Detention"], []], [[], [], []], ("張文華", "羈押", "Detention", target), ("李大明", "羈押", "Detention", partner))!;

        Assert.Empty(core[0]);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void A_name_apart_from_the_list_takes_a_label_the_owner_model_is_confident_of(bool confident, bool taken)
    {
        var core = Core([["Fine"], [], []], [[], [], confident ? ["Questioning"] : []], ("王小明", "到庭", "Questioning", .9f))!;

        Assert.Equal(taken, core[2].Contains("Questioning"));
    }

    [Fact]
    public void Nothing_is_added_where_no_subject_of_the_sentence_kept_a_label() =>
        Assert.Equal([[], [], []], Core([[], [], []], [[], [], ["Questioning"]], ("王小明", "到庭", "Questioning", .9f))!.Select(c => c.ToArray()));
}
