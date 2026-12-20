using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests;

/// <summary>The customer, the Profile 張文華 and the item dated 2017-05-09 of the implausible age at a dated document.</summary>
internal static class DocumentAgeInputs
{
    internal static readonly PartialDate On = new(2017, 5, 9);
    internal static readonly PartialDate Child = new(2006, 7, 15); // 10 on 2017-05-09

    internal static ScreenedSubject Customer(PartialDate dob, Document? document = null) =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, dob, ["TW"], document, null, null, null, [], []);

    internal static SourceProfile Profile(params string[] names) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, names.Length == 0 ? ["張文華"] : names, [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    internal static NewsItem Item(string text, PartialDate? on = null) => new(new("1"), null, "標題", "某報", on ?? On, text);
}
