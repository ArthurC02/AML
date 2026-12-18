using System.ComponentModel;

namespace Aml.Core.PartiesAndLists.Profiles;

public sealed record OfficialListEntry(
    [property: Description("發布機關")] string Authority,
    [property: Description("名單名稱")] string List,
    [property: Description("狀態")] string Status,
    [property: Description("罪名")] string? Offence);
