using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Ages;

namespace Aml.Tests.Unit.PublicTextReading;

internal static class StatedAgeAsserts
{
    internal static NewsStated AgesAre(string name, string text, string ages, bool complete)
    {
        var r = NewsStated.Read(text, name.Split('|'));
        Assert.Equal(complete, r.ReadsCompletely);
        Assert.Equal(ages, Written(r.Ages));
        return r;
    }

    internal static string Written(IEnumerable<StatedAge> ages) => string.Join(",", ages.Select(a =>
        $"{a.Age}{(a.Upper > a.Age ? $"-{a.Upper}" : "")}{(a.StatedAtEventTime ? "@event" : "")}{(a.Uncertain ? "?" : "")}"));
}
