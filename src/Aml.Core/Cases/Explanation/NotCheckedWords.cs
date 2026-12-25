namespace Aml.Core.Cases.Explanation;

public static class NotCheckedWords
{
    public static string Said(string source, string soughtFor, IEnumerable<string> causes) => $"{source}不完整，不得視為查無{soughtFor}（{string.Join("、", causes)}）";
}
