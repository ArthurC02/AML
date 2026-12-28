using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Ages;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Identifiers;

internal static partial class IdentifiersAfterName
{
    private const int MaxAfter = 200, MaxCommaItems = 6, MaxBracketItems = 12;

    internal static void After(WrittenText text, int end, CollectedIdentifiers found)
    {
        var left = text.Read.Length - end;
        var part = text.Part(end, Math.Min(MaxAfter, left));
        var spaced = part.Read.Length > 0 && char.IsWhiteSpace(part.Read[0]) && part.Read[0] != '\n';
        part = part.Part(part.Read.AsSpan().IndexOfAnyExcept(InlineSpaces) is >= 0 and var at ? at : part.Read.Length);
        var rest = part.Read;
        if (rest.Length == 0) return;
        if (rest[0] is '（' or '(') { Bracketed(part, left > MaxAfter, found); return; }
        if (rest[0] is '，' or ',' || spaced) { Listed(part, left > MaxAfter, found); return; }
        if (AgeRightAfter().Match(rest) is { Success: true } a) found.Add(NewsIdentifierKind.Age, part.Part(a.Groups["a"]));
        else if (OccupationAfter.Match(rest) is { Success: true } o) found.Add(NewsIdentifierKind.Occupation, part.Part(o));
        else if (HomeAt().Match(rest) is { Success: true } h && !NotAHome().IsMatch(h.Groups["p"].Value)) found.Add(NewsIdentifierKind.Residence, part.Part(h.Groups["p"]));
    }

    private static void Bracketed(WrittenText rest, bool cut, CollectedIdentifiers found)
    {
        var close = rest.Read.IndexOfAny(['）', ')'], 1);
        var inside = rest.Part(1, (close < 0 ? rest.Read.Length : close) - 1);
        var stop = inside.Read.AsSpan().IndexOfAny(SentenceEnds);
        if (stop >= 0) inside = inside.Part(0, stop);
        else if (close < 0 && cut) found.Bound();
        var items = Items(inside.Split(ItemSeparators));
        if (items.Count > MaxBracketItems) found.Bound();
        var kinds = items.Take(MaxBracketItems).Select(i => IdentifierItem.Kind(i.Read)).ToList();
        var ofTheName = kinds.Zip(items).TakeWhile(k => k.First is { } kind && NamesNobodyElse(kind, k.Second.Read)).Count();
        foreach (var (kind, item) in kinds.Zip(items).Where((k, i) => k.First is not null && (k.First != NewsIdentifierKind.BirthDate || i < ofTheName))) found.Add(kind!.Value, item);
    }

    private static List<WrittenText> Items(IEnumerable<WrittenText> listed)
    {
        var items = listed.Where(i => i.Read.Length > 0).ToList();
        if (items.RemoveAll(i => EthnicGroup().IsMatch(i.Read)) > 0) items.RemoveAll(i => ShortYear().IsMatch(i.Read));
        return items;
    }

    private static bool NamesNobodyElse(NewsIdentifierKind kind, string item) =>
        kind is not (NewsIdentifierKind.Occupation or NewsIdentifierKind.Employer or NewsIdentifierKind.Nationality) || BareDescription.IsMatch(item);

    private static void Listed(WrittenText rest, bool cut, CollectedIdentifiers found)
    {
        var list = rest.Read[0] is '，' or ',' ? rest.Part(1) : rest;
        var stop = list.Read.AsSpan().IndexOfAny(ListEnds);
        if (stop >= 0) list = list.Part(0, stop);
        var items = Items(list.Split(ListSeparators));
        var count = Math.Min(items.Count, MaxCommaItems);
        var read = 0;
        while (read < count && IdentifierItem.Kind(items[read].Read) is { } kind and not (NewsIdentifierKind.Occupation or NewsIdentifierKind.Employer)) found.Add(kind, items[read++]);
        if (read == count && (items.Count > MaxCommaItems || (stop < 0 && cut))) found.Bound();
    }

    private static readonly SearchValues<char> SentenceEnds = SearchValues.Create(TextCharacters.CjkSentenceOrLineEnds);
    private static readonly SearchValues<char> ListEnds = SearchValues.Create(TextCharacters.CjkSentenceOrLineEnds + "（(");
    private static readonly char[] ItemSeparators = ['，', ',', '、', '；', ';', '/', '／'];
    private static readonly char[] InlineSpaces = TextCharacters.InlineSpaces.ToCharArray();
    private static readonly char[] ListSeparators = ['，', ',', .. InlineSpaces];

    [GeneratedRegex($@"^\s?(?:今年|現年|時年)\s?(?<a>{IdentifierItem.AgeNumber})|^(?<a>{StatedAgeForms.ThreeDigits}{StatedAgeForms.AgeUnit})")]
    private static partial Regex AgeRightAfter();

    [GeneratedRegex(@"^\s?\d{2,3}\s?年")]
    private static partial Regex ShortYear();

    private static readonly Regex BareDescription = new($@"^\s*(?:{IdentifierItem.OccupationAlternatives}|\p{{IsCJKUnifiedIdeographs}}{{2}}籍(?:人士|男子|女子|人)?)\s*$");

    [GeneratedRegex(@"^\s?(?:漢|蒙古|回|藏|維吾爾|苗|彝|壯|布依|朝鮮|滿|侗|瑤|白|土家|哈尼|哈薩克|傣|黎|傈僳|佤|畬|高山|拉祜|水|東鄉|納西|景頗|柯爾克孜|土|達斡爾|仫佬|羌|布朗|撒拉|毛南|仡佬|錫伯|阿昌|"
        + "普米|塔吉克|怒|烏孜別克|俄羅斯|鄂溫克|德昂|保安|裕固|京|塔塔爾|獨龍|鄂倫春|赫哲|門巴|珞巴|基諾)族$")]
    private static partial Regex EthnicGroup();

    private static readonly Regex OccupationAfter = new($"^{IdentifierItem.OccupationAlternatives}");

    [GeneratedRegex($@"^(?:位於|位在)(?<p>(?:{IdentifierItem.Places})[\p{{IsCJKUnifiedIdeographs}}\d０-９{TextCharacters.AddressMasks}之\-]{{0,30}}?)(?:之|的)?(?:住處|住所|居所|住居所|租屋處|戶籍地)")]
    private static partial Regex HomeAt();

    [GeneratedRegex("公司|辦公|工廠|銀行|商行|店|及|與|和")]
    private static partial Regex NotAHome();
}
