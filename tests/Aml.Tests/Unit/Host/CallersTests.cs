extern alias platform;

using Microsoft.Extensions.Configuration;
using platform::Aml.Platform.Host;

namespace Aml.Tests.Unit.Host;

[Unit(typeof(Callers))]
public sealed class CallersTests
{
    private const string Agent = "aml-agent@project-1.iam.gserviceaccount.com";

    private static Callers Read(params (string Key, string Value)[] settings) =>
        Callers.Read(new ConfigurationBuilder().AddInMemoryCollection(settings.ToDictionary(s => s.Key, s => (string?)s.Value)).Build());

    [Fact]
    public void A_caller_is_known_by_its_account_with_its_rights_and_no_other_account_is()
    {
        var callers = Read([.. CloudRoles.Caller("agent", ["readUrls"]), .. CloudRoles.Caller("bank", CloudRoles.Operations, ("PageText", "true"))]);

        var (agent, bank) = (callers.OfAccount(Agent)!, callers.OfAccount(CloudRoles.AccountOf("bank"))!);
        Assert.Equal(("agent", false, "bank", true), (agent.Name, agent.Rights.PageText, bank.Name, bank.Rights.PageText));
        Assert.Equal(["readUrls"], agent.Rights.Operations);
        Assert.Null(callers.OfAccount("aml-other@project-1.iam.gserviceaccount.com"));
        Assert.Null(callers.OfAccount(null));
    }

    [Theory]
    [InlineData("Callers:agent:Operations:1", "readUrl", "Callers:agent:Operations must name one or more of readUrls, getDocument, getDocuments, searchWeb, readText, lookupPersons.")]
    [InlineData("Callers:agent:Account", "someone@example.test", "Callers:agent:Account is not set, or is no service account's address.")]
    [InlineData("Callers:Bank:Account", Agent, "Callers:Bank is no caller's name: 1 to 20 small letters.")]
    [InlineData("Callers:kyc:Account", Agent, "Callers:kyc:Operations must name one or more of readUrls, getDocument, getDocuments, searchWeb, readText, lookupPersons.")]
    public void A_wrong_entry_stops_the_start_naming_the_setting(string key, string value, string message) =>
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => Read([.. CloudRoles.Caller("agent", ["readUrls"]).Where(s => s.Key != key), (key, value)])).Message);

    [Fact]
    public void A_misspelt_setting_an_account_given_twice_and_no_caller_at_all_stop_the_start()
    {
        string Refused(params (string, string)[] settings) => Assert.Throws<InvalidOperationException>(() => Read(settings)).Message;

        Assert.Contains("'PageTexts'", Refused([.. CloudRoles.Caller("agent", ["readUrls"], ("PageTexts", "true"))]), StringComparison.Ordinal);
        Assert.Equal("Callers:kyc:Account is Callers:agent's too.", Refused([.. CloudRoles.Caller("agent", ["readUrls"]), ("Callers:kyc:Account", Agent), ("Callers:kyc:Operations:0", "readUrls")]));
        Assert.Equal("Callers is not set: no caller would be served.", Refused());
    }
}
