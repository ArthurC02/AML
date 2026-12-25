using System.ComponentModel;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel;

namespace Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

public sealed record NewsModelEvent(
    [property: Description("事件類型，見 /api/v1/codes")] NewsEventType Type,
    [property: Description("STATED、NEGATED 或 REQUESTED（模型不讀 HEDGED）")] NewsCertainty Certainty,
    [property: Description("至少一句說了此事件的模型機率（各句合併：1 − Π(1 − p)，取兩位小數）；列出的事件都至少 0.4")] double Probability,
    [property: Description("單句機率最高的句子原文，最多 200 字")][property: Sensitivity(Sensitivity.Personal)] string Quote);
