namespace Aml.Tests.Unit.SharedKernel;

/// <summary>A Profile key and its id (external-sources.md#common-path): a list key in the DJ namespace, a web page's in WEB, a
/// judgment's in JY; a page firm's key ends in -F and its number.</summary>
[Unit(typeof(ProfileKey))]
public class ProfileKeyTests
{
    private const string Page = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly PageId Id = PageId.Parse(Page);

    [Fact]
    public void A_firm_key_and_a_person_key_of_the_same_page_never_collide()
    {
        Assert.Equal($"WEB:{Page}-F1", ProfileKey.PageFirm(Id, 1).ToString());
        Assert.NotEqual(ProfileKey.PagePerson(Id, 1), ProfileKey.PageFirm(Id, 1));
        Assert.Equal((true, true, false, false, false), (ProfileKey.PageFirm(Id, 12).IsPageFirm, ProfileKey.PageFirm(Id, 1).IsOfDocument,
            ProfileKey.PagePerson(Id, 1).IsPageFirm, ProfileKey.PagePerson(Id, 12).IsPageFirm, ProfileKey.Of("DJ:1-F1").IsPageFirm));
        Assert.Equal($"{Page}-F1", ProfileKey.PageFirm(Id, 1).Id.Value);
    }

    [Fact]
    public void A_profile_key_reads_back_the_key_a_page_person_was_written_with()
    {
        var key = ProfileKey.PagePerson(Id, 3);
        Assert.Equal(($"WEB:{Page}-3", true, $"{Page}-3", key), (key.ToString(), key.IsOfDocument, key.Id.Value, ProfileKey.Of(key.ToString())));
    }

    [Theory]
    [InlineData("DJ:123", "123", "DJ:123")]
    [InlineData("dj:123", "123", "DJ:123")]
    [InlineData("123", "123", "DJ:123")]
    [InlineData("WEB:" + Page + "-2", Page + "-2", "WEB:" + Page + "-2")]
    [InlineData("web:" + Page + "-2", Page + "-2", "WEB:" + Page + "-2")]
    [InlineData("JY:TPDM,115,金訴,7,20261201,1-2", "TPDM,115,金訴,7,20261201,1-2", "JY:TPDM,115,金訴,7,20261201,1-2")]
    [InlineData("jy:TPDM,115,金訴,7,20261201,1-2", "TPDM,115,金訴,7,20261201,1-2", "JY:TPDM,115,金訴,7,20261201,1-2")]
    public void A_document_s_key_keeps_its_namespace_where_a_list_key_takes_DJ(string value, string id, string key) =>
        Assert.Equal((id, key), (ProfileKey.Of(value).Id.Value, ProfileKey.Of(value).ToString()));

    [Theory]
    [InlineData("DJ:123", false)]
    [InlineData("web:" + Page + "-2", true)]
    [InlineData("JY:TPDM,115,金訴,7,20261201,1-2", true)]
    [InlineData("123", false)]
    public void Only_a_web_page_s_and_a_judgment_s_namespace_is_a_document_s(string value, bool ofDocument) => Assert.Equal(ofDocument, ProfileKey.Of(value).IsOfDocument);

    [Theory]
    [InlineData("WEB:" + Page + "-F12", true)]
    [InlineData("WEB:" + Page + "-f3", true)]
    [InlineData("WEB:" + Page + "-12", false)]
    [InlineData("WEB:" + Page + "-F", false)]
    [InlineData("WEB:" + Page + "-F1x", false)]
    [InlineData("WEB:" + Page + "-Fx1", false)]
    [InlineData("WEB:-F1", false)]
    [InlineData("DJ:1-F1", false)]
    [InlineData("JY:TPDM,115,金訴,7,20261201,1-F1", true)]
    [InlineData("JY:TPDM,115,金訴,7,20261201,1-1", false)]
    public void A_page_firm_key_is_a_document_s_key_ending_in_F_and_digits(string value, bool firm) => Assert.Equal(firm, ProfileKey.Of(value).IsPageFirm);

    [Fact]
    public void A_page_firm_key_is_the_page_id_and_the_firm_number_in_WEB() =>
        Assert.Equal(("WEB:" + Page + "-F7", Page + "-F7", true), (ProfileKey.PageFirm(Id, 7).ToString(), ProfileKey.PageFirm(Id, 7).Id.Value, ProfileKey.PageFirm(Id, 7).IsPageFirm));

    [Fact]
    public void A_key_read_in_any_case_equals_the_same_key() => Assert.Equal(ProfileKey.Of("DJ:123"), ProfileKey.Of("dj:123"));

    // Ordinal: B (66) before a (97), 10 before 9; a culture's order would put a first.
    [Fact]
    public void Keys_are_ordered_as_their_text_ordinally()
    {
        var (b, a, ten, nine) = (ProfileKey.Of("DJ:B"), ProfileKey.Of("DJ:a"), ProfileKey.Of("DJ:10"), ProfileKey.Of("DJ:9"));
        Assert.Equal([ten, nine, b, a], new[] { a, nine, b, ten }.Order());
        Assert.Equal((true, true, false, false), (b < a, b <= ProfileKey.Of("DJ:B"), b > a, a >= ProfileKey.Of("DJ:b")));
        Assert.Equal((0, true), (a.CompareTo(ProfileKey.Of("dj:a")), a > b));
        var same = ProfileKey.Of("dj:B");
        Assert.Equal((false, true, false), (b < same, b >= same, b > same));
    }

    [Fact]
    public void The_default_key_names_no_Profile() => Assert.Throws<InvalidOperationException>(() => default(ProfileKey).ToString());
}
