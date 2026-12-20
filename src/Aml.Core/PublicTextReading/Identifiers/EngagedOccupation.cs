using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Identifiers;

internal static partial class EngagedOccupation
{
    private const int MaxEngaged = 300;

    // A judgment's sentencing reasons (從事水電工作), in the clause naming the person; a role in the offence (車手) or a
    // relative's job is not an occupation.
    internal static void Engaged(string text, int end, CollectedIdentifiers found)
    {
        var sentence = text.AsSpan(end, Math.Min(MaxEngaged, text.Length - end));
        if (sentence.IndexOfAny(EngagedEnds) is var stop and >= 0) sentence = sentence[..stop];
        if (Relative().IsMatch(sentence)) return;
        if (EngagedIn().Match(sentence.ToString()) is not { Success: true } m || CrimeRole().IsMatch(m.Groups["o"].Value)) return;
        var job = m.Groups["o"].Value;
        // 從事虛擬貨幣買賣 is conduct, 從事水電工作 and 擔任營業員 an occupation.
        if (!m.Groups["work"].Success && !IdentifierItem.Occupations.Any(o => job.EndsWith(o, StringComparison.Ordinal)) && !TradeEnd().IsMatch(job)) return;
        found.Add(IdentifierItem.EmployerItem().IsMatch(job) ? NewsIdentifierKind.Employer : NewsIdentifierKind.Occupation, job);
    }

    private static readonly SearchValues<char> EngagedEnds = SearchValues.Create(TextCharacters.CjkSentenceOrLineEnds + "，,");

    [GeneratedRegex(@"(?:從事|現職為?|任職於?|受僱於?|現擔任|擔任)(?<o>\p{IsCJKUnifiedIdeographs}{2,15}?)(?:(?<work>之?工作)|職務|一職|[，,、；)）]|$)")]
    private static partial Regex EngagedIn();

    [GeneratedRegex(@"\p{IsCJKUnifiedIdeographs}[業工員師]$")]
    private static partial Regex TradeEnd();

    [GeneratedRegex(@"車手|收水|收簿|取簿|取款|提款|人頭|水房|話務|機房|詐欺|詐騙|集團|幹部|成員|共犯|角色|工作機會|犯罪|不法|非法|款項|本案|報酬|掩護|罪嫌|用途|之")]
    private static partial Regex CrimeRole();

    [GeneratedRegex(@"[之其](?:妻|夫|子|女|父|母|兄|弟|姊|妹)|配偶|女友|男友")]
    private static partial Regex Relative();
}
