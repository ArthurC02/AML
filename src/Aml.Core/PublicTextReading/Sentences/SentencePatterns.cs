using System.Text.RegularExpressions;

namespace Aml.Core.PublicTextReading.Sentences;

/// <summary>The structure of a sentence's quotes and relations; its words come from <see cref="SentenceWords"/>.</summary>
internal static partial class SentencePatterns
{
    // Non-backtracking: a backtracking engine rescans to the end from every unclosed opening quote (1M 「 is quadratic).
    [GeneratedRegex("「[^」]*」|『[^』]*』|“[^”]*”", RegexOptions.NonBacktracking)]
    internal static partial Regex Quoted();

    [GeneratedRegex("[的之](?:[妻夫女父母兄弟姊姐妹哥岳媳婿姪甥胞兒孫叔伯舅姑嬸]|子(?!公司)|" + SentenceWords.RelationWords + ")")]
    internal static partial Regex Relation();
}
