using System.ComponentModel;

namespace Aml.Core.PartiesAndLists.Profiles;

public sealed record SourceReference(
    [property: Description("來源編號")] string Id,
    [property: Description("來源名稱")] string Name,
    [property: Description("網址")] string? Url,
    [property: Description("發布日期（ISO，依來源精度）")] string? PublishedOn,
    [property: Description("取得日期（ISO）")] string? RetrievedOn);
