using Aml.Core.PublicTextReading.NewsModels.Owners;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>Names joined in a list and the local scope of each (watchlist-and-adverse-information.md#owners).</summary>
[Unit(typeof(NameLists))]
public sealed class NameListsTests
{
    private static readonly HashSet<string>[] Roster = [["張文華"], ["李大明"], ["王小明"]];

    [Fact]
    public void A_longer_form_takes_its_place_before_a_shorter_one_starting_there() =>
        Assert.Equal([[0, 3], [4, 2]], NameLists.Positions("張文華與張文同到", ["張文", "張文華", "張"]));

    [Fact]
    public void A_list_and_a_name_apart_give_each_name_its_own_scope()
    {
        // 張0文1華2、3李4大5明6遭7羈8押9，10王11小12明13到14庭15。16
        const string Text = "張文華、李大明遭羈押，王小明到庭。";

        var sites = NameLists.Sites(Text, Roster, (_, _) => true).ToList();

        Assert.Equal([(0, 0, "張文華", "張文華遭羈押，"), (0, 1, "李大明", "李大明遭羈押，"), (0, 2, "王小明", "王小明到庭。")],
            sites.Select(s => (s.J, s.Who, s.Name, s.Local)));
        Assert.Equal([[0, 1], [2], [2], [0, 1]], new[] { sites[0].Members, sites[0].Peers, sites[2].Members, sites[2].Peers });
        Assert.All(sites, s => Assert.Equal(Text, s.Whole));
    }

    [Theory]
    [InlineData("張文華及李大明遭羈押。", 2)]
    [InlineData("張文華　李大明遭羈押。", 2)]
    [InlineData("張文華 / 李大明遭羈押。", 2)]
    [InlineData("張文華會見李大明。", 0)]
    [InlineData("張文華遭羈押。", 0)]
    public void Names_are_listed_when_only_list_marks_and_at_most_five_characters_part_them(string text, int listed)
    {
        // Names apart without a clause mark between them give no scope that leaves the other out.
        Assert.Equal(listed, NameLists.Sites(text, Roster, (_, _) => true).Count(s => s.Members.Length == 2));
    }

    [Fact]
    public void A_name_or_scope_the_model_cannot_take_is_left_out() =>
        Assert.Empty(NameLists.Sites("張文華、李大明遭羈押。", Roster, (_, scope) => scope.Length > 7));
}
