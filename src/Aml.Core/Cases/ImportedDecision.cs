using System.ComponentModel;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases;

public sealed record ImportedDecision(
    [property: Description("來源欄位")] string Field,
    [property: Description("原文內容")][property: Sensitivity(Sensitivity.Personal)] string Value,
    [property: Description("是否經獨立驗證；舊決定永遠不是系統判斷")] bool IndependentlyVerified = false,
    [property: Description("疑似名單表中此列的名單編號；整案的舊決定為 null")] ProfileId? ProfileId = null);
