using System.ComponentModel;
using Aml.Core.SharedKernel;

namespace Aml.Core.PartiesAndLists.Profiles;

public sealed record OtherIdentifier([property: Description("識別碼名稱")] string Label, [property: Description("號碼")][property: Sensitivity(Sensitivity.Identifier)] string Number);
