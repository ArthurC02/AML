using System.Text.Json;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Host;

/// <summary>A PartialDate in the stored and wire JSON: its parts, precision and latest day, a null part left out; read
/// whatever the order of its members and refused as its constructor refuses it (a missing year, a month 13).</summary>
[Unit(typeof(AmlJson))]
public class PartialDateJsonTests
{
    public static TheoryData<PartialDate?, string> Written => new()
    {
        { new PartialDate(1980), """{"year":1980,"precision":"YEAR","latestDay":"1980-12-31"}""" },
        { new PartialDate(1980, 5), """{"year":1980,"month":5,"precision":"MONTH","latestDay":"1980-05-31"}""" },
        { new PartialDate(1980, 5, 20), """{"year":1980,"month":5,"day":20,"precision":"DAY","latestDay":"1980-05-20"}""" },
        { null, "null" },
    };

    [Theory]
    [MemberData(nameof(Written))]
    public void A_date_is_written_and_read_back_as_the_same_text(PartialDate? date, string json)
    {
        Assert.Equal(json, JsonSerializer.Serialize(date, AmlJson.Options));
        Assert.Equal(date, JsonSerializer.Deserialize<PartialDate?>(json, AmlJson.Options));
    }

    [Theory]
    [InlineData("""{"year":1980}""", 1980, null, null)]
    [InlineData("""{"day":20,"month":5,"year":1980}""", 1980, 5, 20)]
    [InlineData("""{"year":"1980","month":"5"}""", 1980, 5, null)]
    [InlineData("""{"year":1980,"precision":"DAY","latestDay":"x"}""", 1980, null, null)]
    public void A_date_is_read_from_its_parts_alone(string json, int year, int? month, int? day) =>
        Assert.Equal(new PartialDate(year, month, day), JsonSerializer.Deserialize<PartialDate>(json, AmlJson.Options));

    [Theory]
    [InlineData("""{"month":5}""")]
    [InlineData("""{"year":1980,"month":13}""")]
    [InlineData("""{"year":2001,"month":2,"day":29}""")]
    [InlineData("""{"year":2001,"day":1}""")]
    public void A_date_its_type_cannot_hold_is_refused(string json) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => JsonSerializer.Deserialize<PartialDate>(json, AmlJson.Options));
}
