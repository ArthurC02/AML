namespace Aml.Tests.Unit.SharedKernel;

/// <summary>A public document's key and a judgment's id (platform-contract.md#document-keys, external-sources.md#court-judgments-source-1).</summary>
[Unit(typeof(DocumentKeys), typeof(JudgmentId))]
public class DocumentKeysTests
{
    private const string Judgment = "TPDM,115,金訴,7,20261201,1";
    private const string Page = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData(Judgment, "TPD", "M")]
    [InlineData(" " + Judgment + "\r\n", "TPD", "M")]
    [InlineData("TPSV,115,台上,12,20261201,3", "TPS", "V")]
    public void A_judgment_s_id_says_its_court_and_kind(string text, string court, string kind)
    {
        Assert.True(JudgmentId.TryParse(text, out var id));
        Assert.Equal((text.Trim(), court, kind), (id!.ToString(), id.Court, id.Kind));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("TPDM,115,金訴,7,20261201")]
    [InlineData(Judgment + ",2")]
    [InlineData("TPDM,115,,7,20261201,1")]
    [InlineData("TPM,115,金訴,7,20261201,1")]
    [InlineData("tpdm,115,金訴,7,20261201,1")]
    [InlineData("TPDM,115,金 訴,7,20261201,1")]
    [InlineData("TPDM,115,金\n訴,7,20261201,1")]
    public void Anything_else_is_no_judgment_s_id(string? text)
    {
        Assert.False(JudgmentId.TryParse(text, out var id));
        Assert.Null(id);
        Assert.Throws<FormatException>(() => JudgmentId.Parse(text!));
        if (text is not null) Assert.Throws<System.Text.Json.JsonException>(() => System.Text.Json.JsonSerializer.Deserialize<JudgmentId>(System.Text.Json.JsonSerializer.Serialize(text), AmlJson.Options));
    }

    [Fact]
    public void An_id_past_the_longest_is_none()
    {
        var longest = Judgment + new string('1', JudgmentId.MaxLength - Judgment.Length);
        Assert.Equal((true, false), (JudgmentId.TryParse(longest, out _), JudgmentId.TryParse(longest + "1", out _)));
    }

    [Theory]
    [InlineData("WEB:" + Page, true)]
    [InlineData("JY:" + Judgment, true)]
    [InlineData("WEB:1", false)]
    [InlineData("JY:1", false)]
    [InlineData("DJ:1", false)]
    [InlineData(Page, false)]
    [InlineData(null, false)]
    public void A_key_names_the_page_its_document_is_held_under_and_other_text_is_none(string? text, bool key)
    {
        Assert.Equal(key, DocumentKeys.TryRead(text, out var source, out var page));
        if (!key) return;
        var judgment = source == DocumentSource.Judgment ? JudgmentId.Parse(Judgment) : null;
        Assert.Equal((text, judgment is null ? PageId.Parse(Page) : PageId.Of("JY:" + Judgment)), (DocumentKeys.Of(page, judgment), page));
    }
}
