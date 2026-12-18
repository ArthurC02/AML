using System.ComponentModel;

namespace Aml.Core.IdentityAdjudication;

public sealed record MatchWeightTerm(
    [property: Description("證據群組與層級（GROUP:LEVEL）")] string Level,
    [property: Description("同一人在此層級的比例（m）；參數集未給此層級時為 null，權重 0（未計權重）")] double? M,
    [property: Description("不同人在此層級的比例（u）；出生日期層級已乘以名單出生日期個數；未計權重時為 null")] double? U,
    [property: Description("權重 log2(m/u)，單位 bit；表示相符的層級最低為 0（執行時代入的 u 高於 m 時）；未計權重時為 0")] double Weight,
    [property: Description("u 的來源：姓名相同（NAME:EXACT）而客戶國籍有姓名統計時為 NAME_STATISTICS:<國家>（該姓名在人口中的比例）；取自參數集時為 null")] string? USource = null,
    [property: Description("此項重述同一事實已比對的群組（例如新聞所載性別重述 GENDER），不計權重（0）；其他為 null")] string? Restates = null,
    [property: Description("參數集未給此層級而借用的層級：NAME:PARTIAL_FAR 借用 NAME:PARTIAL_NEAR 的 m 與 u（較遠的姓名不會比較近的姓名更不利於排除）；其他為 null")] string? ParametersFrom = null);
