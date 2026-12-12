using Aml.Core.PartiesAndLists.Retrieval;

namespace Aml.Tests.Unit.PartiesAndLists;

/// <summary>A Profile key and its id: a list key in the DJ namespace, a received page's in WEB.</summary>
[Unit(typeof(ProfileKeys))]
public class ProfileKeysTests
{
    [Theory]
    [InlineData("DJ:123", "123", "DJ:123")]
    [InlineData("dj:123", "123", "DJ:123")]
    [InlineData("123", "123", "DJ:123")]
    [InlineData("WEB:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef-2", "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef-2", "WEB:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef-2")]
    [InlineData("web:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef-2", "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef-2", "WEB:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef-2")]
    public void A_web_key_keeps_its_namespace_where_a_list_key_takes_DJ(string value, string id, string key) =>
        Assert.Equal((id, key), (ProfileKeys.IdOf(value), ProfileKeys.KeyOf(value)));
}
