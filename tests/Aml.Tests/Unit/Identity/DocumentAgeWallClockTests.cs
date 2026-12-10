using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;
using Aml.Infra.Html;

namespace Aml.Tests.Unit.Identity;

[Collection("Wall-clock bounded tests")]
public class DocumentAgeWallClockTests
{
    private static readonly PartialDate On = new(2017, 5, 9);
    private static readonly PartialDate Child = new(2006, 7, 15);

    private static ScreenedSubject Customer(PartialDate dob, Document? document = null) =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, dob, ["TW"], document, null, null, null, [], []);

    private static SourceProfile Profile(params string[] names) =>
        new("DJ:1", Gender.Male, names.Length == 0 ? ["張文華"] : names, [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static NewsItem Item(string text, PartialDate? on = null) => new("1", null, "標題", "某報", on ?? On, text);

    [Fact]
    public void A_huge_item_of_failing_mentions_is_read_in_linear_time_and_gives_no_hint()
    {
        var text = string.Concat(Enumerable.Repeat("被告張文華否認", 1_000_000 / 7));
        var started = ThreadTime.Now;
        Assert.Null(HardConflictGate.ImplausibleAgeAtDocument(Customer(Child), Profile(), [Item(text)]));
        var took = ThreadTime.Now - started;
        Assert.True(took < TimeSpan.FromSeconds(1), $"took {took} of processor time");
    }
}
