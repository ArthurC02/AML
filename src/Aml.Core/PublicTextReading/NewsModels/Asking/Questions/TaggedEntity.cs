using Aml.Core.PublicTextReading.NamedPersons;

namespace Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

internal sealed record TaggedEntity(string Name, IReadOnlyList<string> Forms, string Role, int Mentions)
{
    internal static bool IsOrganisation(string role) => role.StartsWith("ORG-", StringComparison.Ordinal);

    internal static NewsParty? Party(string role) => role[(role.IndexOf('-', StringComparison.Ordinal) + 1)..] switch
    {
        "Suspect" => NewsParty.Suspect,
        "Victim" => NewsParty.Victim,
        "Official" => NewsParty.Official,
        _ => null,
    };
}
