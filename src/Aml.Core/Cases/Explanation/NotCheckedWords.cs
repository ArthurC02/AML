namespace Aml.Core.Cases.Explanation;

public static class NotCheckedWords
{
    /// <summary>A source the Case asked that did not check everything, never worded as nothing found.</summary>
    public static string Said(string source, string soughtFor, IEnumerable<string> causes) => $"{source}不完整，不得視為查無{soughtFor}（{string.Join("、", causes)}）";
}
