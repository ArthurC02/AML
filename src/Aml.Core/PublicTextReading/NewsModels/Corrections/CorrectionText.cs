namespace Aml.Core.PublicTextReading.NewsModels.Corrections;

internal static class CorrectionText
{
    private static readonly System.Text.RegularExpressions.Regex Clause = new(@"[^，,；;。！？!?\r\n]+");

    internal static System.Text.RegularExpressions.MatchCollection Clauses(string text) => Clause.Matches(text);

    internal const string SameCaseWords = "本案|共同";
    internal const string CountLead = "^(?:共|共計|合計|計)?$";
    internal const string NameJoiners = @"^[、與及暨和\s]+$";
    internal const char ExceptMark = '除';
    internal const char RemainderMark = '餘';
    internal const char AndOthersMark = '等';
}
