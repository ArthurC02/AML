using System.Text.Json;
using Aml.Core.Cases;
using Aml.Infra.Platform;

namespace Aml.Tests.Unit.Host;

[Unit(typeof(AmlJson))]
public class ProfileKeyJsonTests
{
    private static readonly ProfileKey List = ProfileKey.Of("DJ:90000011");
    private static readonly ProfileKey Web = ProfileKey.Of("WEB:0a19-1");

    [Fact]
    public void A_profile_key_is_written_as_its_text_and_read_back()
    {
        var change = new PairChange(new("90000011"), List, PairChangeKind.Added, null, "HIT");
        var json = JsonSerializer.Serialize(change, AmlJson.Options);

        Assert.Equal("""{"profileId":"90000011","profileKey":"DJ:90000011","kind":"ADDED","to":"HIT","fromLeaning":"NONE","toLeaning":"NONE"}""", json);
        Assert.Equal(change, JsonSerializer.Deserialize<PairChange>(json, AmlJson.Options));
    }

    [Theory]
    [InlineData(true, "\"WEB:0a19-1\"")]
    [InlineData(false, "null")]
    public void A_nullable_profile_key_is_its_text_or_null(bool given, string expected)
    {
        ProfileKey? key = given ? Web : null;
        var json = JsonSerializer.Serialize(key, AmlJson.Options);

        Assert.Equal(expected, json);
        Assert.Equal(key, JsonSerializer.Deserialize<ProfileKey?>(json, AmlJson.Options));
    }

    [Fact]
    public void A_profile_key_as_a_dictionary_key_is_its_text()
    {
        var byKey = new Dictionary<ProfileKey, int> { [List] = 1, [Web] = 2 };
        var json = JsonSerializer.Serialize(byKey, AmlJson.Options);

        Assert.Equal("""{"DJ:90000011":1,"WEB:0a19-1":2}""", json);
        Assert.Equal(byKey, JsonSerializer.Deserialize<Dictionary<ProfileKey, int>>(json, AmlJson.Options));
    }

    [Fact]
    public void The_platform_wire_writes_and_reads_the_same_text()
    {
        var json = JsonSerializer.Serialize(Web, PlatformJson.Wire);

        Assert.Equal("\"WEB:0a19-1\"", json);
        Assert.Equal(Web, JsonSerializer.Deserialize<ProfileKey>(json, PlatformJson.Wire));
    }

    [Theory]
    [InlineData("\"dj:1\"", "DJ:1")]
    [InlineData("\"1\"", "DJ:1")]
    public void A_read_key_is_the_key_its_text_names(string json, string expected) =>
        Assert.Equal(expected, JsonSerializer.Deserialize<ProfileKey>(json, AmlJson.Options).ToString());

    [Fact]
    public void A_token_that_is_no_text_is_refused() =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ProfileKey>("7", AmlJson.Options));

    [Theory]
    [InlineData("""{"profileId":"1","kind":"ADDED"}""")]
    [InlineData("""{"profileId":"1","profileKey":null,"kind":"ADDED"}""")]
    public void A_missing_profile_key_fails_the_read(string json) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PairChange>(json, AmlJson.Options));

    [Fact]
    public void A_default_profile_key_cannot_be_written() =>
        Assert.Throws<InvalidOperationException>(() => JsonSerializer.Serialize(default(ProfileKey), AmlJson.Options));
}
