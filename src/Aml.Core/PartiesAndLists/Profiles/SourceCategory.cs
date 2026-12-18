using System.ComponentModel;

namespace Aml.Core.PartiesAndLists.Profiles;

public sealed record SourceCategory([property: Description("名單類別")] string Category, [property: Description("名單子類別")] string? Subcategory);
