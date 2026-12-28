using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests;

internal static class DocumentAgeInputs
{
    internal static readonly PartialDate On = new(2017, 5, 9);
    internal static readonly PartialDate Child = new(2006, 7, 15);

    internal static ScreenedSubject Customer(PartialDate dob, PartyIdentification? identification = null) => PairInputs.Customer() with { DateOfBirth = dob, Identification = identification };

    internal static NewsItem Item(string text, PartialDate? on = null) => new(new("1"), null, "標題", "某報", on ?? On, text);
}
