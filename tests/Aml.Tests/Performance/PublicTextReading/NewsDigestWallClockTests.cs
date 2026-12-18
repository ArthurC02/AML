using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Infra.SharedKernel.Html;
using static Aml.Tests.NewsDigestInputs;

namespace Aml.Tests.Performance.PublicTextReading;

[Collection("Wall-clock bounded tests")]
[Performance(typeof(NewsDigest))]
public class NewsDigestWallClockTests
{
    [Fact]
    public void Empty_clauses_preserve_the_condition_without_allocating_a_trigger_search_for_each_separator()
    {
        const string start = "一旦罪證確鑿";
        const string end = "王大明即遭羈押，但王大明獲判無罪。";
        var text = start + string.Concat(Enumerable.Repeat("，,", 500)) + end;
        Digest(start + "，" + end); // Warm up the same readers before counting allocations.

        var before = GC.GetAllocatedBytesForCurrentThread();
        var digest = Digest(text);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal([(NewsEventType.Detention, NewsCertainty.Hedged), (NewsEventType.Acquittal, NewsCertainty.Stated)],
            digest.Events.Select(e => (e.Type, e.Certainty)));
        Assert.True(allocated < 1_048_576, $"Reading 1,000 clause separators allocated {allocated} bytes");
    }

    [Theory]
    [InlineData("digits")]
    [InlineData("clauses")]
    [InlineData("anonymised")]
    [InlineData("triggers")]
    public void Hostile_text_is_read_in_bounded_time(string shape)
    {
        var news = shape switch
        {
            "digits" => "搜索" + new string('1', 2_000_000),
            "clauses" => string.Concat(Enumerable.Repeat("，搜索" + new string('洗', 20_000), 100)),
            "anonymised" => string.Concat(Enumerable.Repeat("王男、", 1_000_000)),
            _ => string.Concat(Enumerable.Repeat("王大明遭起訴，", 300_000)),
        };
        var started = ThreadTime.Now;
        Digest(news);
        // Quadratic reading of two million characters would take hours.
        var took = ThreadTime.Now - started;
        Assert.True(took < TimeSpan.FromSeconds(15), $"{shape} took {took} of processor time");
    }

    [Fact]
    public void A_long_text_is_read_in_linear_time_with_capped_lists()
    {
        var started = ThreadTime.Now;
        var d = Digest(string.Concat(Enumerable.Repeat("王大明遭起訴，李四遭羈押。被告張三被判處有期徒刑1年。", 20_000)) + new string('「', 100_000));
        var took = ThreadTime.Now - started;
        Assert.True(took < TimeSpan.FromSeconds(5), $"took {took} of processor time");
        Assert.Equal(100, d.Events.Count);
        Assert.True(d.People.Count <= 50);
    }
}
