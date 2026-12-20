using System.ComponentModel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.PartiesAndLists.Profiles;

public sealed record ProfileRole(
    [property: Description("職稱")] string Title,
    [property: Description("機構")] string Organization,
    [property: Description("起始日期")] PartialDate? From,
    [property: Description("結束日期")] PartialDate? To = null);
