using System.ComponentModel;
using Aml.Core.SharedKernel;

namespace Aml.Core.PartiesAndLists.Profiles;

public sealed record ProfileNotePart(
    [property: Description("原文標籤，例如 Last Reviewed Date、Keywords、People mentioned、Companies mentioned、Profile；第一個標籤前的文字為 null")] string? Label,
    [property: Description("該段原文")][property: Sensitivity(Sensitivity.Personal)] string Text);
