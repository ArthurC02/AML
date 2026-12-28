namespace Aml.Core.PublicTextReading.NamedPersons;

public enum NewsMatch { ProfileName, ProfileSurname, OtherPerson }

public sealed record DocumentMention(int At, int Length);

internal sealed record Mention(int At, int Length, string Key, string Name, NewsMatch Match, string? Role, bool Anonymous = false)
{
    internal string? WrittenRole { get; init; } = Role;

    internal const int MaxMentions = 2000, MaxPerName = 500;

    internal bool IsBystander => Role is { } role && NewsRoles.PartyOf(role) is NewsPartyRole.Official or NewsPartyRole.Witness or NewsPartyRole.Victim;
}
