using Aml.Core.PublicTextReading.NewsModels;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(ModelInUse))]
public class ModelInUseTests
{
    [Theory]
    [InlineData(true, "v1", "v1", ModelStanding.Current)]
    [InlineData(true, "v2", "v1", ModelStanding.NotCurrent)]
    [InlineData(true, null, "v1", ModelStanding.NotCurrent)]
    [InlineData(false, null, "v1", ModelStanding.Unknown)]
    [InlineData(true, "v1", null, ModelStanding.Unknown)]
    public void A_reading_is_current_only_when_this_host_s_own_model_has_its_version(bool knownHere, string? version, string? readBy, ModelStanding standing) =>
        Assert.Equal(standing, new ModelInUse(knownHere, version).StandingOf(readBy));
}
