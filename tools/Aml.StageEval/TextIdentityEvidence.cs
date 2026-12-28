using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.StageEval;

internal sealed record EvidenceFlags(bool Age = false, bool BirthDate = false, bool Gender = false,
    bool FullId = false, bool MaskedId = false, bool Residence = false, bool Employment = false, bool MaskedName = false);

internal static class TextIdentityEvidence
{
    internal const string IdPattern = @"(?<![A-Za-zＡ-Ｚａ-ｚ0-9０-９])[A-ZＡ-Ｚ][0-9０-９○〇Ｏ*＊XＸ]{9}(?![A-Za-zＡ-Ｚａ-ｚ0-9０-９○〇Ｏ*＊Ｘ])";
    internal const string GenderBefore = @"(?:男子|女子|婦人|之子|之女)[ \t　]*$";
    internal const string GenderAfter = @"^[ \t　]*(?:先生|女士|小姐|(?:男子|女子|婦人|[（(，,]?[ \t　]*[男女])(?=$|[ \t　，,。；;）)]))";
    internal const string IdLabel = @"^(?:(?:國民)?身分證(?:統一編號|字號|號碼)?[ \t　]*[:：]?[ \t　]*)?";
    internal const string AnonymousForm = @"^(?:[\p{IsCJKUnifiedIdeographs}A-ZＡ-Ｚ][男女]|\p{IsCJKUnifiedIdeographs}{1,2}姓[^\s]*)$";
    internal const string Home = @"^(?:現)?(?:居住|住居|設籍|住|居)(?:在|於)?(?<place>[\p{IsCJKUnifiedIdeographs}0-9０-９○Ｏ〇之-]{2,30})";
    internal const string Party = @"(?:被告|告訴人|原告|上訴人|被上訴人|聲請人|相對人|被害人|證人|受刑人|抗告人)$";
    private const string FullStandIn = "A100000001";
    private const string MaskedStandIn = "B100000002";
    private static readonly Regex Id = new(IdPattern);
    private static readonly Regex Before = new(GenderBefore);
    private static readonly Regex After = new(GenderAfter);
    private static readonly Regex Anonymous = new(AnonymousForm);
    private static readonly Regex Residence = new(Home);
    private static readonly Regex PartyRole = new(Party);
    private static readonly Regex NumberLabel = new(IdLabel);

    internal static EvidenceFlags Read(string text, string[] forms)
    {
        forms = forms.Where(f => !string.IsNullOrWhiteSpace(f) && text.Contains(f, StringComparison.Ordinal)).Distinct().ToArray();
        if (forms.Length == 0)
            throw new InvalidDataException("No labelled name occurs in the document.");
        var maskedName = forms.All(f => CjkText.IsMasked(f) || Anonymous.IsMatch(f));
        forms = forms.Where(f => IsPresent(text, f)).ToArray();
        if (forms.Length == 0)
            return new(MaskedName: maskedName);
        var state = new ScanState(text.Split('\n'), forms, new(Age: HasAge(text, forms), MaskedName: maskedName));
        return state.Scan();
    }

    private sealed class ScanState(string[] lines, string[] forms, EvidenceFlags flags)
    {
        private EvidenceFlags result = flags;

        internal EvidenceFlags Scan()
        {
            for (var i = 0; i < lines.Length; i++)
                ScanLine(i);
            return result;
        }

        private void ScanLine(int index)
        {
            var line = lines[index].TrimEnd('\r');
            var present = forms.Where(f => line.Contains(f, StringComparison.Ordinal)).ToArray();
            if (present.Length == 0)
                return;
            ReadItems(MarkNumbers(line), present);
            foreach (var form in present)
                ScanOccurrences(index, line, form);
        }

        private void ScanOccurrences(int index, string line, string form)
        {
            for (var at = 0; (at = line.IndexOf(form, at, StringComparison.Ordinal)) >= 0; at += form.Length)
                ScanOccurrence(index, line, form, at);
        }

        private void ScanOccurrence(int index, string line, string form, int at)
        {
            var before = line[..at];
            var after = line[(at + form.Length)..];
            if (!form.Any(TextCharacters.IsCjk) && (InWord(before.LastOrDefault()) || InWord(after.FirstOrDefault())))
                return;
            ReadInline(form, before, after);
            if (!PartyRole.IsMatch(string.Concat(before.Where(c => !char.IsWhiteSpace(c)))) || !PartyItems(after).All(IsPartyItem))
                return;
            ScanPartyContinuation(index + 1, form);
        }

        private void ReadInline(string form, string before, string after)
        {
            if (Before.IsMatch(before) || After.IsMatch(after))
                result = result with { Gender = true };
            var tail = after.TrimStart(' ', '　', '\t', '，', ',', '（', '(');
            var end = tail.IndexOfAny(['，', ',', '。', '；', ';', '）', ')', '！', '？']);
            if (!result.BirthDate && NewsBirthDates.Parse((end < 0 ? tail : tail[..end]).Trim()) is not null)
                result = result with { BirthDate = true };
            if (Residence.Match(tail) is { Success: true } home &&
                NewsIdentifiers.Read($"{form}（{home.Groups["place"].Value}）", [form]).Any(v => v.Kind == NewsIdentifierKind.Residence))
                result = result with { Residence = true };
            var valueStart = NumberLabel.Match(tail).Length;
            if (Id.Match(tail, valueStart) is { Success: true } number && number.Index == valueStart)
                ReadItems($"{form}（{MarkNumbers(number.Value)}）", [form]);
        }

        private void ScanPartyContinuation(int startLine, string form)
        {
            for (var j = startLine; j < lines.Length; j++)
            {
                var fields = PartyItems(lines[j]);
                if (fields.Length == 0 || !fields.All(IsPartyItem))
                    break;
                ReadPartyFields(form, fields);
            }
        }

        private void ReadPartyFields(string form, string[] fields)
        {
            foreach (var field in fields)
            {
                var header = $"{form}（{MarkNumbers(field)}）";
                ReadItems(header, [form]);
                if (!result.Age && HasAge(header, forms))
                    result = result with { Age = true };
            }
        }

        private void ReadItems(string passage, string[] names)
        {
            var items = NewsIdentifiers.Read(passage, names.Where(n => n.Any(TextCharacters.IsCjk)));
            var ofWords = NewsIdentifiers.Read(passage, names.Where(n => !n.Any(TextCharacters.IsCjk)), wholeMentionsAmong: names);
            foreach (var item in items.Concat(ofWords))
                result = ApplyItem(result, item);
        }
    }

    private static EvidenceFlags ApplyItem(EvidenceFlags result, NewsIdentifier item) => item.Kind switch
    {
        NewsIdentifierKind.Gender => result with { Gender = true },
        NewsIdentifierKind.BirthDate when item.Text is { } birth && NewsBirthDates.Parse(birth) is not null => result with { BirthDate = true },
        NewsIdentifierKind.IdNumber when item.Number == CjkText.Mask(FullStandIn) => result with { FullId = true },
        NewsIdentifierKind.IdNumber when item.Number == CjkText.Mask(MaskedStandIn) => result with { MaskedId = true },
        NewsIdentifierKind.Residence when item.Text is { } home && Residence.IsMatch(home) => result with { Residence = true },
        NewsIdentifierKind.Occupation or NewsIdentifierKind.Employer => result with { Employment = true },
        _ => result
    };

    private static bool HasAge(string passage, string[] forms) => NewsStated.Read(passage, forms).Ages.Any(a => !a.Uncertain);

    private static bool IsPartyItem(string field) => NewsIdentifiers.Read($"甲乙丙（{MarkNumbers(field)}）", ["甲乙丙"]).Count > 0;

    private static string[] PartyItems(string field)
    {
        var body = field.Trim().Trim('（', '(', '）', ')', '，', ',').Trim();
        return body.Length == 0 ? [] : body.Split(['，', ',', '、', '；', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static string MarkNumbers(string line) => Id.Replace(line,
        m => m.Value.Skip(1).Any(c => c is not (>= '0' and <= '9' or >= '０' and <= '９')) ? MaskedStandIn : FullStandIn);

    private static bool IsPresent(string text, string form)
    {
        var isCjk = form.Any(TextCharacters.IsCjk);
        for (var at = 0; (at = text.IndexOf(form, at, StringComparison.Ordinal)) >= 0; at += form.Length)
        {
            var end = at + form.Length;
            if (isCjk || ((at == 0 || !InWord(text[at - 1])) && (end == text.Length || !InWord(text[end]))))
                return true;
        }
        return false;
    }

    private static bool InWord(char c) => char.IsLetterOrDigit(c) || c is '-' or '\'' or '’' ||
        char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark;
}
