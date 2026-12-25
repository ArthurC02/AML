namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(ProfileKey))]
public class ProfileKeyTests
{
    private const string Document = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly DocumentId Id = DocumentId.Parse(Document);

    [Fact]
    public void A_firm_key_and_a_person_key_of_the_same_document_never_collide()
    {
        Assert.Equal($"WEB:{Document}-F1", ProfileKey.DocumentFirm(Id, 1).ToString());
        Assert.NotEqual(ProfileKey.DocumentPerson(Id, 1), ProfileKey.DocumentFirm(Id, 1));
        Assert.Equal((true, true, false, false, false), (ProfileKey.DocumentFirm(Id, 12).IsDocumentFirm, ProfileKey.DocumentFirm(Id, 1).IsOfDocument,
            ProfileKey.DocumentPerson(Id, 1).IsDocumentFirm, ProfileKey.DocumentPerson(Id, 12).IsDocumentFirm, ProfileKey.Of("DJ:1-F1").IsDocumentFirm));
        Assert.Equal($"{Document}-F1", ProfileKey.DocumentFirm(Id, 1).Id.Value);
    }

    [Fact]
    public void A_profile_key_reads_back_the_key_a_document_person_was_written_with()
    {
        var key = ProfileKey.DocumentPerson(Id, 3);
        Assert.Equal(($"WEB:{Document}-3", true, $"{Document}-3", key), (key.ToString(), key.IsOfDocument, key.Id.Value, ProfileKey.Of(key.ToString())));
    }

    [Theory]
    [InlineData("DJ:123", "123", "DJ:123")]
    [InlineData("dj:123", "123", "DJ:123")]
    [InlineData("123", "123", "DJ:123")]
    [InlineData("WEB:" + Document + "-2", Document + "-2", "WEB:" + Document + "-2")]
    [InlineData("web:" + Document + "-2", Document + "-2", "WEB:" + Document + "-2")]
    [InlineData("JY:TPDM,115,金訴,7,20261201,1-2", "TPDM,115,金訴,7,20261201,1-2", "JY:TPDM,115,金訴,7,20261201,1-2")]
    [InlineData("jy:TPDM,115,金訴,7,20261201,1-2", "TPDM,115,金訴,7,20261201,1-2", "JY:TPDM,115,金訴,7,20261201,1-2")]
    public void A_document_s_key_keeps_its_namespace_where_a_list_key_takes_DJ(string value, string id, string key) =>
        Assert.Equal((id, key), (ProfileKey.Of(value).Id.Value, ProfileKey.Of(value).ToString()));

    [Theory]
    [InlineData("DJ:123", false)]
    [InlineData("web:" + Document + "-2", true)]
    [InlineData("JY:TPDM,115,金訴,7,20261201,1-2", true)]
    [InlineData("123", false)]
    public void Only_a_web_page_s_and_a_judgment_s_namespace_is_a_document_s(string value, bool ofDocument) => Assert.Equal(ofDocument, ProfileKey.Of(value).IsOfDocument);

    [Theory]
    [InlineData("WEB:" + Document + "-F12", true)]
    [InlineData("WEB:" + Document + "-f3", true)]
    [InlineData("WEB:" + Document + "-12", false)]
    [InlineData("WEB:" + Document + "-F", false)]
    [InlineData("WEB:" + Document + "-F1x", false)]
    [InlineData("WEB:" + Document + "-Fx1", false)]
    [InlineData("WEB:-F1", false)]
    [InlineData("DJ:1-F1", false)]
    [InlineData("JY:TPDM,115,金訴,7,20261201,1-F1", true)]
    [InlineData("JY:TPDM,115,金訴,7,20261201,1-1", false)]
    public void A_document_firm_key_is_a_document_s_key_ending_in_F_and_digits(string value, bool firm) => Assert.Equal(firm, ProfileKey.Of(value).IsDocumentFirm);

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
