using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.PublicTextReading.NewsModels.Participants;

/// <summary>A word of the path round a trigger: its place, its class and, for a mention, the entity.</summary>
internal readonly record struct Word(int At, int Class, int Actor);

/// <summary>The word classes the participant models read (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal static class WordClasses
{
    internal const int Own = 1, Suspect = 2, Victim = 3, Official = 4, Organisation = 5, OtherPerson = 6, Trigger = 7, Boundary = 8;

    // Each group a class from 9 on, in this order; a match takes the first group that matched.
    private const int BeforeFirstGroup = 8;

    private static readonly Regex Lexical = new(
        @"(?<role>被告|主嫌|嫌犯|嫌疑人|犯嫌|犯罪嫌疑人|上訴人|受刑人)|(?<other>被害人|目擊者|證人|法官|警方|檢方|檢察官|律師|辯護人|代理人|告訴人|員警)|(?<deny>不予|不得|撤銷|不應|駁回|否認|未經|不服|並未|無罪|無須|尚未)|(?<request>聲請|請求|求處|建請)|(?<old>曾因|曾犯|曾經|先前|另案|前科|前案|此前|原審|一審)|(?<current>本案|本件|此次|這次|本次|本院)|(?<plural>共同|分別|全案|各自|均|一起|一併|等人|多人|兩人)|(?<and>、|以及|及|與|和)|(?<refer>他們|他|她|該名|其|渠|該)|(?<new>另|至於|惟|但|其中|而)|(?<punct>[，,：:；;])|(?<passive>遭|被|將|經|由|對|予以|依法)|(?<result>裁定|宣判|諭知|判決|查獲|當場|認定|確定|執行)|(?<phase>之後|後來|隨即|隨後|後|再|嗣|如今|直到)|(?<possess>的|之|所|向|為|屬於)",
        RegexOptions.Compiled);

    /// <summary>A sentence's words, unordered: the lexical classes, the triggers, then each entity's mentions.</summary>
    internal static IEnumerable<Word> Of(string s, IReadOnlyList<TaggedEntity> roster) =>
        Lexical.Matches(s).SelectMany(m => Enumerable.Range(1, m.Groups.Count - 1).Where(i => m.Groups[i].Success).Take(1)
                .Select(i => new Word(m.Index, BeforeFirstGroup + i, -1)))
            .Concat(EventTriggers.Placed(s).Select(c => new Word(c.Match.Index, Trigger, -1)))
            .Concat(roster.SelectMany((r, k) => r.Forms.Where(f => f.Length > 1).SelectMany(f => Places(s, f)).Distinct().Select(i => new Word(i, ClassOf(r.Role), k))));

    private static int ClassOf(string role) => role switch
    {
        "PER-Suspect" => Suspect,
        "PER-Victim" => Victim,
        "PER-Official" => Official,
        _ => TaggedEntity.IsOrganisation(role) ? Organisation : OtherPerson,
    };

    /// <summary>Each place the form is written, ignoring case, the next looked for after it.</summary>
    internal static IEnumerable<int> Places(string s, string form)
    {
        for (var i = s.IndexOf(form, StringComparison.OrdinalIgnoreCase); i >= 0; i = s.IndexOf(form, i + form.Length, StringComparison.OrdinalIgnoreCase)) yield return i;
    }
}
