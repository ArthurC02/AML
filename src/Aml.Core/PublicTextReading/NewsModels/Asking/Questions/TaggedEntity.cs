using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

internal sealed record TaggedEntity(string Name, IReadOnlyList<string> Forms, string Role, int Mentions)
{
    internal const string SuspectRole = "PER-Suspect", VictimRole = "PER-Victim", OfficialRole = "PER-Official";

    internal bool IsSuspect => Role == SuspectRole;

    internal bool Organisation => IsOrganisation(Role);

    internal bool WrittenIn(string text) => Forms.Any(f => text.Contains(f, StringComparison.Ordinal));

    internal bool MentionedIn(string text) => WrittenIn(text) || text.Contains(Name, StringComparison.Ordinal);

    internal IEnumerable<int> PlacesIn(string text) => Forms.SelectMany(f => WordPlaces.Apart(text, f, StringComparison.OrdinalIgnoreCase)).Distinct();

    internal bool NamedIn(string text) => WrittenIn(text) && !SentenceText.OnlyAsRelation(text, Forms);

    internal static bool IsOrganisation(string role) => role.StartsWith("ORG-", StringComparison.Ordinal);

    internal NewsPartyRole? Party => Role[(Role.IndexOf('-', StringComparison.Ordinal) + 1)..] switch
    {
        "Suspect" => NewsPartyRole.Suspect,
        "Victim" => NewsPartyRole.Victim,
        "Official" => NewsPartyRole.Official,
        _ => null,
    };
}
