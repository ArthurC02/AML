using System.Text.RegularExpressions;

namespace Aml.Core.PublicTextReading.Sentences;

internal static partial class SentencePatterns
{
    [GeneratedRegex("「[^」]*」|『[^』]*』|“[^”]*”", RegexOptions.NonBacktracking)]
    internal static partial Regex Quoted();

    [GeneratedRegex("[的之](?:[妻夫女父母兄弟姊姐妹哥岳媳婿姪甥胞兒孫叔伯舅姑嬸]|子(?!公司)|" + SentenceWords.RelationWords + ")")]
    internal static partial Regex Relation();
}
