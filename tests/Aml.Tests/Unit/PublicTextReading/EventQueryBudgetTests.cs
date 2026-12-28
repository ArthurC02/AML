using Aml.Core.PublicTextReading.NewsModels;
using static Aml.Tests.Unit.PublicTextReading.NewsModelInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsModelReading))]
public sealed class EventQueryBudgetTests
{
    private const string Name = "陳春蘭", Opening = Name + "到庭。現場查證。警方依法逮捕。";

    [Theory]
    [InlineData(1194, 0, 1200, true)]
    [InlineData(1195, 0, 1198, false)]
    [InlineData(1193, 1, 1199, true)]
    public void A_paired_confirmation_spends_three_left_classifications_or_none(int fillers, int repeats, int expected, bool listed)
    {
        var filler = Enumerable.Range(0, fillers).Select(i => $"{Name}出庭{i}。");
        var text = Opening + string.Concat(filler) + string.Concat(Enumerable.Repeat(Name + "出庭0。", repeats));
        var model = new FakeNewsModel(Suspects(Name), (Name, "逮捕", "Arrest", .87f));

        var result = NewsModelReading.Read(text, [], model);

        Assert.Equal(expected, model.Classifications);
        Assert.Equal(listed ? 1 : 0, Assert.Single(result.Entities).Events.Count);
    }
}
