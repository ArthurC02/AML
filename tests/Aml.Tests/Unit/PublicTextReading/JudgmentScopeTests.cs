using Aml.Hosting.PublicTextReading;
using Aml.Services.PublicTextReading.Judgments;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The kinds and courts collected (external-sources.md#court-judgments-source-1), and the settings they come from.</summary>
[Unit(typeof(JudgmentScope), typeof(JudgmentCollectionConfiguration))]
public class JudgmentScopeTests
{
    private static JudgmentScope Read(params (string Key, string Value)[] settings)
    {
        var services = new ServiceCollection();
        services.AddJudgmentCollection(new ConfigurationBuilder().AddInMemoryCollection(settings.Select(s => KeyValuePair.Create("Judgments:" + s.Key, (string?)s.Value))).Build());
        return (JudgmentScope)services.Single(s => s.ServiceType == typeof(JudgmentScope)).ImplementationInstance!;
    }

    [Theory]
    [InlineData("TPDM,115,金訴,7,20261201,1", true, false)]
    [InlineData("KSDM,115,金訴,7,20261201,1", true, false)]
    [InlineData("TPDV,115,訴,7,20261201,1", false, true)]
    [InlineData("KSDV,115,訴,7,20261201,1", false, false)]
    public void Criminal_judgments_of_every_court_unless_set_otherwise(string id, bool byDefault, bool civilOfTaipei)
    {
        Assert.Equal(byDefault, Read().Covers(JudgmentId.Parse(id)));
        Assert.Equal(civilOfTaipei, Read(("Kinds:0", "V"), ("Courts:0", "TPD")).Covers(JudgmentId.Parse(id)));
    }

    [Theory]
    [InlineData("Kinds:0", "m")]
    [InlineData("Kinds:0", "CRIMINAL")]
    [InlineData("Courts:0", "TPDM")]
    [InlineData("Kinds", "M")]
    [InlineData("Courts", "TPD,KSD")]
    [InlineData("User", "someone")]
    [InlineData("Password", "hidden")]
    public void A_setting_that_would_collect_something_else_stops_the_start(string key, string value)
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => Read((key, value)));
        Assert.StartsWith("Judgments:", thrown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("hidden", thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_scope_in_another_order_is_the_same()
    {
        Assert.Equal(Read(("Kinds:0", "M"), ("Kinds:1", "V")).ToString(), Read(("Kinds:0", "V"), ("Kinds:1", "M")).ToString());
        Assert.NotEqual(Read().ToString(), Read(("Courts:0", "TPD")).ToString());
    }
}
