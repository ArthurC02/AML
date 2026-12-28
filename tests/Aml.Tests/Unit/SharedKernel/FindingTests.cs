using System.Text.Json;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(Finding))]
public class FindingTests
{
    [Theory]
    [InlineData("MODEL_READ", "MODEL_READ", null)]
    [InlineData("AMBIGUOUS:國籍 1", "AMBIGUOUS", "國籍 1")]
    [InlineData("UNPARSEABLE:candidate_row:12", "UNPARSEABLE", "candidate_row:12")]
    [InlineData("UNPARSEABLE:新聞資訊_1.txt:header", "UNPARSEABLE", "新聞資訊_1.txt:header")]
    [InlineData("UNPARSEABLE:", "UNPARSEABLE", "")]
    [InlineData("", "", null)]
    public void The_written_form_is_the_code_and_the_place_and_reads_back_whole(string written, string code, string? place)
    {
        var finding = Finding.Parse(written);
        Assert.Equal((code, place, written), (finding.Code, finding.Place, finding.ToString()));
        Assert.Equal(finding, Finding.Of(code, place));
        Assert.Equal(finding, JsonSerializer.Deserialize<Finding>(JsonSerializer.Serialize(written, AmlJson.Options), AmlJson.Options));
    }

    [Fact]
    public void A_code_holds_no_separator() => Assert.Throws<ArgumentException>(() => Finding.Of("AMBIGUOUS:國籍"));

    [Theory]
    [InlineData("AMBIGUOUS:國籍", true)]
    [InlineData("AMBIGUOUS:國籍 2", true)]
    [InlineData("AMBIGUOUS:地址", false)]
    [InlineData("AMBIGUOUS", false)]
    [InlineData("UNPARSEABLE:國籍", false)]
    public void A_field_is_asked_with_its_numbered_ones(string written, bool ambiguous) => Assert.Equal(ambiguous, Finding.Parse(written).Is(Findings.Ambiguous, "國籍"));
}
