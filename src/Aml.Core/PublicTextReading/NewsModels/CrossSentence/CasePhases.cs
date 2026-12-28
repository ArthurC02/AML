using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.Participants.Words;

namespace Aml.Core.PublicTextReading.NewsModels.CrossSentence;

internal static class CasePhases
{
    internal const int ThisCase = -2, EarlierHearing = -1, Unsaid = 0, EarlierTime = 1, EarlierCase = 2;

    private static readonly Regex Changes = new(@"(?<same>原審|前審|一審|二審|三審|歷審|更審|發回|上訴審|前經.{0,9}法院|原判決|先前裁定|原裁定)|(?<now>本案|本次|本件|此案|這次|這起|這回|現今|如今|目前|這宗|近來)|(?<old>前案|他案|另案|舊案|前科|累犯|刑滿|出獄|服刑|假釋|曾犯|前因|曾因|前曾|曾遭|曾被|過去曾|早年曾|另因)|(?<back>過去|早年|當年|先前|此前|曾經|曾於|之前|早在|多年前)|(?<switch>至於|另名|另位|另一名|另外一名)");

    private sealed class Carry
    {
        internal HashSet<int> Last = [];
        internal int Left;
    }

    private static int Code(Match m)
    {
        if (m.Groups["same"].Success) return EarlierHearing;
        if (m.Groups["now"].Success) return ThisCase;
        if (m.Groups["old"].Success) return EarlierCase;
        return m.Groups["back"].Success ? EarlierTime : Unsaid;
    }

    internal static int[] Of(IReadOnlyList<string> lines, IReadOnlyList<TaggedEntity> people)
    {
        var forms = PersonSpan.FormsOfOnePerson(people);
        var carry = new Carry();
        return [.. lines.Select(s => Step(s, [.. PersonSpan.KeptApart(PersonSpan.Within(s, forms)).Select(t => t.Person).Where(a => people[a].IsSuspect)], carry))];
    }

    private static int Step(string s, HashSet<int> named, Carry carry)
    {
        int start = carry.Left > 0 && (named.Count == 0 || named.Overlaps(carry.Last)) ? 1 : 0;
        if (start == 0) carry.Left = 0;
        var recent = Changes.Matches(s).LastOrDefault();
        var phase = recent == null ? start : Code(recent);
        if (phase == EarlierCase) carry.Last = named;
        carry.Left = phase switch { EarlierCase => 2, <= Unsaid => 0, _ => carry.Left - 1 };
        return phase;
    }
}
