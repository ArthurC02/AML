using System.Text.RegularExpressions;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization;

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
    private static readonly Regex Id = new(IdPattern), Before = new(GenderBefore), After = new(GenderAfter),
        Anonymous = new(AnonymousForm), Residence = new(Home), PartyRole = new(Party), NumberLabel = new(IdLabel);
    private static readonly ScreenedSubject EmptySubject = new(SubjectRole.Customer, null, [], null, null, [], null, null, null, null, [], []);
    // NewsIdentifiers masks each number before returning it. Two fixed stand-ins preserve the
    // distinction without retaining any original number, while using its normal attribution.
    private const string FullStandIn = "A100000001", MaskedStandIn = "B100000002";

    internal static EvidenceFlags Read(string text, string[] forms)
    {
        forms = forms.Where(f => !string.IsNullOrWhiteSpace(f) && text.Contains(f, StringComparison.Ordinal)).Distinct().ToArray();
        if (forms.Length == 0) throw new InvalidDataException("No labelled name occurs in the document.");
        var maskedName = forms.All(f => CjkText.IsMasked(f) || Anonymous.IsMatch(f));
        forms = forms.Where(f => IsPresent(text, f)).ToArray();
        if (forms.Length == 0) return new(MaskedName: maskedName);
        // StatedAges splits sentences itself. Its full-form option gives Latin names word
        // boundaries, but excludes anonymised CJK names, which this measurement also counts.
        var profiles = forms.GroupBy(f => !f.Any(CjkText.IsCjk)).Select(group =>
            (Latin: group.Key, Profile: new SourceProfile(ProfileKey.Of(""), null, group.ToArray(), [], [], [], [], [], [], [], null, [], []))).ToArray();
        bool HasAge(string passage) => profiles.Any(p => StatedAgeCheck.Check(EmptySubject, p.Profile,
            [new NewsItem(new(""), null, "", null, null, passage)], fullFormsOnly: p.Latin) is not null);
        var result = new EvidenceFlags(Age: HasAge(text), MaskedName: maskedName);

        // Test an isolated party-field item beside a neutral name. An anonymised form such as
        // 張男 can itself supply a gender, even when the following line is a new party.
        static bool IsPartyItem(string field) =>
            NewsIdentifiers.Read($"甲乙丙（{MarkNumbers(field)}）", ["甲乙丙"]).Count > 0;
        static string[] PartyItems(string field)
        {
            var body = field.Trim().Trim('（', '(', '）', ')', '，', ',').Trim();
            if (body.Length == 0) return [];
            return body.Split(['，', ',', '、', '；', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        void ReadItems(string passage, string[] names)
        {
            var items = NewsIdentifiers.Read(passage, names, wholeWords: true);
            foreach (var item in items)
                result = item.Kind switch
                {
                    NewsIdentifierKind.Gender => result with { Gender = true },
                    NewsIdentifierKind.BirthDate when item.Text is { } birth && NewsBirthDates.Parse(birth) is not null => result with { BirthDate = true },
                    NewsIdentifierKind.IdNumber when item.Number == CjkText.Mask(FullStandIn) => result with { FullId = true },
                    NewsIdentifierKind.IdNumber when item.Number == CjkText.Mask(MaskedStandIn) => result with { MaskedId = true },
                    NewsIdentifierKind.Residence when item.Text is { } home && Residence.IsMatch(home) => result with { Residence = true },
                    NewsIdentifierKind.Occupation or NewsIdentifierKind.Employer => result with { Employment = true },
                    _ => result
                };
        }

        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            var present = forms.Where(f => line.Contains(f, StringComparison.Ordinal)).ToArray();
            if (present.Length == 0) continue;
            var marked = MarkNumbers(line);
            ReadItems(marked, present);
            foreach (var form in present)
            {
                for (int at = 0; (at = line.IndexOf(form, at, StringComparison.Ordinal)) >= 0; at += form.Length)
                {
                    var before = line[..at];
                    var after = line[(at + form.Length)..];
                    if (!form.Any(CjkText.IsCjk) && (InWord(before.LastOrDefault()) || InWord(after.FirstOrDefault()))) continue;
                    if (Before.IsMatch(before) || After.IsMatch(after)) result = result with { Gender = true };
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
                    if (!PartyRole.IsMatch(string.Concat(before.Where(c => !char.IsWhiteSpace(c)))) ||
                        !PartyItems(after).All(IsPartyItem)) continue;
                    for (int j = i + 1; j < lines.Length; j++)
                    {
                        var fields = PartyItems(lines[j]);
                        if (fields.Length == 0 || !fields.All(IsPartyItem)) break;
                        foreach (var field in fields)
                        {
                            var header = $"{form}（{MarkNumbers(field)}）";
                            ReadItems(header, [form]);
                            if (!result.Age && HasAge(header)) result = result with { Age = true };
                        }
                    }
                }
            }
        }
        return result;
    }

    private static string MarkNumbers(string line) => Id.Replace(line,
        m => m.Value.Skip(1).Any(c => c is not (>= '0' and <= '9' or >= '０' and <= '９')) ? MaskedStandIn : FullStandIn);

    private static bool IsPresent(string text, string form)
    {
        var isCjk = form.Any(CjkText.IsCjk);
        for (int at = 0; (at = text.IndexOf(form, at, StringComparison.Ordinal)) >= 0; at += form.Length)
        {
            int end = at + form.Length;
            if (isCjk || ((at == 0 || !InWord(text[at - 1])) && (end == text.Length || !InWord(text[end])))) return true;
        }
        return false;
    }

    private static bool InWord(char c) => char.IsLetterOrDigit(c) || c is '-' or '\'' or '’' ||
        char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark;

    internal static void SelfCheck()
    {
        const string name = "張文華";
        var empty = new EvidenceFlags();
        (string Sentence, EvidenceFlags Expected)[] cases =
        [
            ("張文華今年四十五歲。", empty with { Age = true }),
            ("張文華（民國70年2月3日生）。", empty with { BirthDate = true }),
            ("張文華（70年次）。", empty with { BirthDate = true }),
            ("張文華民國70年出生。", empty with { BirthDate = true }),
            ("張文華女士出席。", empty with { Gender = true }),
            ("其母之子張文華出席。", empty with { Gender = true }),
            ("張文華之女出席。", empty),
            ("張文華男子氣概十足。", empty),
            ("張文華（A123456789）。", empty with { FullId = true }),
            ("張文華身分證號碼：A123456789，另一人（女，70年次，經理）到庭。", empty with { FullId = true }),
            ("被 告 張文華\n身分證統一編號：A12○*XXX89\n住臺北市", empty with { MaskedId = true, Residence = true }),
            ("被告 張文華\n男\n45歲\n70年次\nA123456789\n住臺北市", empty with { Age = true, BirthDate = true, Gender = true, FullId = true, Residence = true }),
            ("被告 張文華 男\nA123456789", empty with { Gender = true, FullId = true }),
            ("張文華，居臺北市。", empty with { Residence = true }),
            ("經理張文華到庭。", empty with { Employment = true }),
            ("張文華到庭，證人（男，45歲，70年次，A123456789，A12○*XXX89，住臺北市，經理）陳述。", empty),
            ("被告 張文華\n被告 甲○明\n身分證統一編號：A123456789", empty),
            ("張文華（A1234567890）。", empty),
        ];
        for (int i = 0; i < cases.Length; i++)
            if (Read(cases[i].Sentence, [name]) != cases[i].Expected)
                throw new InvalidOperationException($"Identity evidence self-check row {i + 1} failed.");
        if (!Read("被告張○華到庭。", [name, "張○華"]).MaskedName ||
            Read("張○華又名張文華。", [name, "張○華"]).MaskedName)
            throw new InvalidOperationException("Identity evidence name masking self-check failed.");
        if (Read("被告 張男\n被告 甲○明\nA123456789", ["張男"]).FullId)
            throw new InvalidOperationException("Identity evidence party boundary self-check failed.");
        if (Read("Rose-Mary, aged 45, testified.", ["Mary"]) != empty ||
            Read("Mary arrived. Rose-Mary, aged 45, testified.", ["Mary"]).Age ||
            !Read("Mary, aged 45, testified.", ["Mary"]).Age)
            throw new InvalidOperationException("Identity evidence Latin word boundary self-check failed.");
        try { Read("另一人到庭。", [name]); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Identity evidence missing name self-check failed.");
    }
}
