namespace Aml.Core.PublicTextReading.NewsModels.Corrections;

/// <summary>The wording the checks on the model's answers share.</summary>
internal static class CorrectionText
{
    internal const string OtherCaseWords = "另案|另一起|另一案|另宗|前案|另件|另有一案";
    private static readonly System.Text.RegularExpressions.Regex OtherCase = new(OtherCaseWords);

    internal static bool NamesOtherCase(string text) => OtherCase.IsMatch(text);

    private static readonly System.Text.RegularExpressions.Regex Clause = new(@"[^，,；;。！？!?\r\n]+");

    internal static System.Text.RegularExpressions.MatchCollection Clauses(string text) => Clause.Matches(text);

    internal const string SameCaseWords = "本案|共同";
    internal const string CountLead = "^(?:共|共計|合計|計)?$";
    internal const string NameJoiners = @"^[、與及暨和\s]+$";
    internal const char ExceptMark = '除';
    internal const char RemainderMark = '餘';
    internal const char AndOthersMark = '等';
    internal const char HouseholdMark = '戶';
    internal const char OffenderMark = '犯';
}
