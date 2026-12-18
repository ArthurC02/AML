namespace Aml.Core.PublicTextReading.NewsModels.Corrections;

/// <summary>The wording the checks on the model's answers share.</summary>
internal static class CorrectionText
{
    internal const string OtherCaseWords = "另案|另一起|另一案|另宗|前案|另件|另有一案";
    private static readonly System.Text.RegularExpressions.Regex OtherCase = new(OtherCaseWords);

    internal static bool NamesOtherCase(string text) => OtherCase.IsMatch(text);

    private static readonly System.Text.RegularExpressions.Regex Clause = new(@"[^，,；;。！？!?\r\n]+");

    internal static System.Text.RegularExpressions.MatchCollection Clauses(string text) => Clause.Matches(text);
}
