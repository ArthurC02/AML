using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests;

internal static class NotesAgeInputs
{
    internal static readonly PartialDate Child = new(2002, 6, 15);

    internal static ScreenedSubject Customer(PartyIdentification? identification = null, PartialDate? dob = null) =>
        PairInputs.Customer() with { DateOfBirth = dob ?? Child, Identification = identification };

    internal static SourceProfile Profile(string text, string? label = "Profile", string latin = "Chang Wen-hua", string? other = null) =>
        PairInputs.Listed("張文華", latin) with { Notes = PairInputs.Notes(text, label, other) };
}
