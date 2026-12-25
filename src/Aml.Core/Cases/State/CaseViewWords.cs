namespace Aml.Core.Cases.State;

internal static class CaseViewWords
{
    public const string NeverAnalyzed = "尚未分析";

    public static string NoEffectiveResult(int currentRevision) => $"尚無生效的分析結果：最新 revision {currentRevision} 未完成";

    public static string LabelCount(string label, int count) => $"，{label} {count} 個";

    public static string Conclusion(string resultLabel, string resultCode, int revision, int hitCount, string byResult) =>
        $"案件結果 {resultLabel}（{resultCode}，revision {revision}）：{hitCount} 個 hit{byResult}";

    public static string DocumentsNotRead(int named, int notRead) => $"；案件網址 {named} 頁中有 {notRead} 頁未讀入";

    public static string Added(string? said) => said is null ? "" : $"；{said}";

    public static string NewerIncomplete(int currentRevision) => $"；revision {currentRevision} 未完成，未取代此結果";

    public const string PrerequisitesOnly = "僅前提條件相符";
}
