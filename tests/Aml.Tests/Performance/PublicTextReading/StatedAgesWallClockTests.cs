using Aml.Core.PublicTextReading.Ages;
using Aml.Infra.SharedKernel.Html;

namespace Aml.Tests.Performance.PublicTextReading;

[Collection("Wall-clock bounded tests")]
[Performance(typeof(StatedAges))]
public class StatedAgesWallClockTests
{
    [Fact]
    public void Many_aliases_or_a_long_article_cost_linear_time()
    {
        var aliases = Enumerable.Range(0, 10_000).Select(i => $"Alias{i}").ToList();
        var article = string.Concat(Enumerable.Repeat("(x。", 10_000));
        var started = ThreadTime.Now;
        Assert.Null(StatedAges.FindStatedAge(article, aliases));
        var took = ThreadTime.Now - started;
        Assert.True(took < TimeSpan.FromSeconds(5), $"stated age took {took} of processor time");
        Assert.Equal(45, StatedAges.FindStatedAge("Alias7, aged 45", aliases));
    }
}
