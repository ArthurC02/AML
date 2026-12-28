using System.ComponentModel;

namespace Aml.Core.PartiesAndLists.Profiles;

public sealed record OfficialListEntry(
    [property: Description("發布機關")] string Authority,
    [property: Description("名單名稱")] string List,
    [property: Description("狀態")] string Status,
    [property: Description("罪名")] string? Offence)
{
    private static readonly string[] SanctionWords = ["Sanction", "Specially Designated", "制裁"];
    private static readonly string[] WantedWords = ["Wanted", "通緝"];
    private static readonly string[] NotInForceStatuses = ["Delisted", "Inactive", "Removed", "Expired", "Revoked", "已除名", "解除"];

    public bool NamesSanction() => ListHolds(SanctionWords);

    public bool IsActive() => IsActiveStatus(Status);

    internal static bool IsActiveStatus(string status) => status.Trim().Equals("Active", StringComparison.OrdinalIgnoreCase);

    public bool NoLongerInForce() => NotInForceStatuses.Contains(Status.Trim(), StringComparer.OrdinalIgnoreCase);

    public bool IsActiveWantedList() => IsActive() && ListHolds(WantedWords);

    private bool ListHolds(string[] words) => words.Any(word => List.Contains(word, StringComparison.OrdinalIgnoreCase));
}
