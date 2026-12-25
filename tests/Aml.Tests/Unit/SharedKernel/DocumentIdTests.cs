using Aml.Core.PublicTextReading.Documents;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(DocumentId))]
public class DocumentIdTests
{
    private const string Known = "0a19321d829332193f4b2fdf8349753a4411e557bea94406edafde4397f92cbf";

    [Fact]
    public void The_document_id_is_the_whole_sha256_of_the_canonical_url_in_lower_case_hex()
    {
        var (canonical, _) = PageUrl.Read("HTTPS://News.Example.test/case/7?utm_source=feed#top");
        Assert.Equal(("https://news.example.test/case/7", Known), (canonical, DocumentId.Of(canonical!).ToString()));
    }

    [Theory]
    [InlineData(Known, true)]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000", true)]
    [InlineData("0a19321d82933219", false)]
    [InlineData("0a19321d829332193f4b2fdf8349753a4411e557bea94406edafde4397f92cb", false)]
    [InlineData("0a19321d829332193f4b2fdf8349753a4411e557bea94406edafde4397f92cbf0", false)]
    [InlineData("0A19321D829332193F4B2FDF8349753A4411E557BEA94406EDAFDE4397F92CBF", false)]
    [InlineData("0a19321d829332193f4b2fdf8349753a4411e557bea94406edafde4397f92cbg", false)]
    [InlineData("../readings/0a19321d829332193f4b2fdf8349753a4411e557bea94406edafde43", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_64_lower_case_hex_digits_parse_and_read_back_as_written(string? text, bool parses)
    {
        var parsed = DocumentId.TryParse(text, out var id);

        Assert.Equal((parses, parses ? text : null), (parsed, parsed ? id.ToString() : null));
        Assert.Equal(!parses, id == default);
    }

    [Fact]
    public void Parse_refuses_text_that_is_no_id() =>
        Assert.Throws<FormatException>(() => DocumentId.Parse("0a19321d82933219"));

    [Fact]
    public void The_default_names_no_document()
    {
        Assert.NotEqual(default, DocumentId.Parse(new string('0', 64)));
        Assert.NotEqual(default, DocumentId.Of(""));
        Assert.Throws<InvalidOperationException>(() => default(DocumentId).ToString());
    }
}
