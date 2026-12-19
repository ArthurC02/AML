using System.Globalization;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Ages;
using Aml.Infra.SharedKernel.Html;

namespace Aml.Tests.Performance.PublicTextReading;

[Collection("Wall-clock bounded tests")]
[Performance(typeof(StatedAges), typeof(NewsStated), typeof(UnreadAges))]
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

    // A long run of digits or Chinese numerals in every age-like form next to the name: each form tries a number only where a
    // run starts, so the cost stays linear.
    [Theory]
    [InlineData("張文華{0}歲", '1')]
    [InlineData("張文華，{0}歲左右", '1')]
    [InlineData("{0}歲的張文華", '1')]
    [InlineData("Chang Wen-hua, aged {0} to", '1')]
    [InlineData("張文華（約{0}至{0}歲）", '1')]
    [InlineData("{0}歲至{0}歲的張文華", '1')]
    [InlineData("張文華{0}幾歲", '1')]
    [InlineData("{0}-{0}-year-old Chang Wen-hua", '1')]
    [InlineData("Chang Wen-hua, {0} to {0} months old", '1')]
    [InlineData("王大同、張文華為{0}歲、{0}歲左右", '1')]
    [InlineData("張文華，{0}多歲", '、')]
    [InlineData("張文華{0}歲", '十')]
    [InlineData("{0}多歲的張文華", '十')]
    public void A_long_numeral_run_next_to_a_name_costs_linear_time(string form, char numeral)
    {
        var text = string.Format(CultureInfo.InvariantCulture, form, new string(numeral, 100_000));
        var started = ThreadTime.Now;
        NewsStated.Read(text, ["張文華", "Chang Wen-hua"]);
        var took = ThreadTime.Now - started;
        Assert.True(took < TimeSpan.FromSeconds(5), $"the stated reading took {took} of processor time");
    }

    // One sentence of 100,000 repeats: the name and an age in every one, so every mention has ages within reach; a unit
    // followed by a range or choice mark is crossed by the walk of the next (30歲至), each walked once.
    [Theory]
    [InlineData("張文華30歲至")]
    [InlineData("30歲或")]
    [InlineData("張文華，3歲女兒")]
    [InlineData("李四（45歲）、張文華（30歲）")]
    [InlineData("Chang Wen-hua, aged 45 or ")]
    [InlineData("張文華，30歲至40歲、")]
    [InlineData("張文華，約45歲")]
    [InlineData("王大同、張文華為七八十歲、45歲到")]
    [InlineData("Chang Wen-hua y/o in his 40s 3 months old ")]
    [InlineData("Chang Wen-hua aged ")]   // no digit after any marker: each search stays inside its window
    [InlineData("Chang Wen-hua y/o ")]
    [InlineData("30-to-40-year-old Chang Wen-hua, aged about 45 ")]
    public void Repeated_mentions_and_ages_cost_linear_time(string unit)
    {
        var text = string.Concat(Enumerable.Repeat(unit, 100_000));
        var started = ThreadTime.Now;
        NewsStated.Read(text, ["張文華", "Chang Wen-hua"]);
        var took = ThreadTime.Now - started;
        Assert.True(took < TimeSpan.FromSeconds(5), $"the stated reading took {took} of processor time");
    }

    // The sentence-wide scan: 100,000 unread markers, each looked up against the mentions of 101 name forms.
    [Fact]
    public void Many_unread_markers_and_name_forms_cost_linear_time()
    {
        var text = string.Concat(Enumerable.Repeat("甲，乙丙十歲", 100_000));
        var names = Enumerable.Range(0, 100).Select(i => $"乙丙{i:D2}").Prepend("甲").ToList();
        var started = ThreadTime.Now;
        NewsStated.Read(text, names);
        var took = ThreadTime.Now - started;
        Assert.True(took < TimeSpan.FromSeconds(5), $"the stated reading took {took} of processor time");
    }
}
