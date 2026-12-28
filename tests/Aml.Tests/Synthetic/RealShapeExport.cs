using System.Globalization;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Synthetic;

public sealed partial class SyntheticCaseGenerator
{
    private static readonly string[] Courts = ["臺灣高等法院", "臺灣臺北地方法院", "臺灣高雄地方法院"];

    private sealed record RealShapeBank(Person Customer, string? Alias, string? Title, string? BirthPlace, PartialDate? Opened);

    private sealed record RealShapeListed(string Id, Person Person, Person Customer, RealShapeVariant Variant)
    {
        public string EnglishName => $"{Person.RomanSurname} {Person.RomanGiven}";
    }

    private string CustomerExport(RealShapeBank b) => string.Join('\n',
        "基本資料", "客戶號碼", $"C{r.Next(1_000_000, 9_999_999)}", "客戶別名", b.Alias ?? "-", "性別", GenderWord(b.Customer.Gender),
        "客戶名稱", b.Customer.BankEnglish, "出生日期", DayOf(b.Customer.Dob), "證件種類", "身分證統一編號", "國籍 1", "Taiwan", "發照地", "-",
        "本地名稱", b.Customer.Hant, "出生地點", b.BirthPlace ?? "-", "證件號碼", b.Customer.NationalId, "國籍 2", "-",
        "詳細資料", "客戶類型", "個人", "職業", "服務業(7)", "職稱", b.Title ?? "", "稅號/統一編號", "-", "年收入", "0") + "\n"
        + (b.Opened is { } o ? $"開戶日期\n{DayOf(o)}\n" : "");

    private static string CaseTableExport(RealShapeListed l, bool same, string reason) =>
        "編號\t被偵測到的名字\t資料類別\t關聯方參考號碼\t資料來源\t是否符合名單？\n"
        + $"1\t{l.Customer.Hant}\t客戶\t-\t客戶名稱\t-\n\n疑似符合的名單資料\n"
        + "編號\t姓名/名稱\t相似度分數\tSDN禁制類別\t名單資料編號\t是否符合名單？\t理由\tIs RCA?\tName Property\n"
        + "全不符合\t全符合\tPEP\t黑名單\t負面新聞\n"
        + $"1\t{l.Person.Hant}\t100\tDJ PRIMARY\t{l.Id}\t{(same ? "-" : "未符合")}\t{(same ? "符合" : "-")}\t{reason}\t不是\t\t\t\n";

    private static string ProfileExport(RealShapeListed l, PartialDate? death, string notes) => string.Join('\n',
        $"Profile_ID:\t{l.Id}", "記錄類型:\tPerson", $"性別:\t{(l.Person.Gender == Gender.Male ? "Male" : "Female")}", $"已故?:\t{(l.Variant.Death is null ? "False" : "True")}", "狀態:\tActive",
        "主要名稱:", "編號\t名字\t姓", $"1\t{l.Person.RomanGiven}\t{l.Person.RomanSurname}", $"OSN\t{l.Person.Hant}",
        "國家資料:", "編號\t類型\t國家", "1\tCountry of Reported Allegation\tTaiwan", "2\tResident of\tTaiwan",
        "3\tCitizenship\tTaiwan" + (death is { } d ? $"\n日期:\n編號\t類型\t日期\n1\tDate of Death\t{Precisely(d)}" : ""),
        "類別:", "編號\t描述1\t描述2", "1\tSpecial Interest Person (SIP)\tFraud", notes) + "\n";

    private string NotesExport(RealShapeListed l, int i)
    {
        var reviewed = new DateOnly(2026, r.Next(1, 11), r.Next(1, 28));
        var notes = $"Last Reviewed Date: {reviewed.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture)} "
            + "Keywords: fraud, breach of trust Companies mentioned: Sample Trading Co. "
            + $"Profile: {Narrative(l)}";
        return i % 3 == 0
            ? "ProfileNotes:\n" + notes.Replace(" Keywords:", "\nKeywords:", StringComparison.Ordinal).Replace(" with fraud.", "\nwith fraud.", StringComparison.Ordinal)
            : "Watchlist ProfileNotes: " + notes;
    }

    private static string Narrative(RealShapeListed l)
    {
        var (n, born) = (l.EnglishName, l.Customer.Dob);
        var dob = new DateOnly(born.Year, born.Month!.Value, born.Day!.Value);
        return l.Variant.Birth is { } birth ? BirthNarrative(birth, n, dob) : EventNarrative(l.Variant.Event, n, dob);
    }

    private static string Long(DateOnly d) => d.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    private static string BirthNarrative(NotesBirth birth, string n, DateOnly dob)
    {
        var y = dob.Year;
        return birth switch
        {
            NotesBirth.FarFullDate => $"{n} was born on {Long(dob.AddYears(-30))}. He was charged by the Sample District Prosecutors Office in {y + 25} with fraud.",
            NotesBirth.FarYear => $"{n}, born {y - 25}, was indicted in {y + 30} with fraud.",
            NotesBirth.LabelForm => $"{n} (Date of Birth: {dob.AddYears(-20).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}) was charged in {y + 33} with fraud.",
            NotesBirth.BornLater => $"{n} was born on {Long(dob.AddYears(25))} and was charged in {y + 45} with fraud.",
            NotesBirth.OwnBirthDate => $"{n} was born on {Long(dob)}. He was charged in {y + 30} with fraud.",
            NotesBirth.RelativeBirth => $"{n}'s father was born in {y - 30}. {n} was charged in {y + 30} with fraud.",
            NotesBirth.RelativeLabelLine => $"Spouse: Lin Mei-ling. DOB: {y - 25}. {n} was charged in {y + 30} with fraud.",
            NotesBirth.PronounAfterRelative => $"{n}'s uncle ran a farm. He was born in {y - 30}. {n} was charged in {y + 30} with fraud.",
            NotesBirth.Namesake => $"Another {n}, born {y - 30}, was convicted in {y - 5}. {n} was charged in {y + 30} with fraud.",
            NotesBirth.YearTypo => $"{n} was born in {y + 1}. He was charged in {y + 30} with fraud.",
            NotesBirth.FarAndNear => $"{n} was born in {y - 30}. Other records give {n}'s date of birth as {Long(dob)}. He was charged in {y + 30} with fraud.",
            NotesBirth.DifferentNamesake => $"A different {n}, born {y - 30}, was convicted in {y - 5}. {n} was charged in {y + 30} with fraud.",
            NotesBirth.FatherWithHonorific => $"His father, Mr. {n}, born {y - 28}, ran a farm. {n} was charged in {y + 30} with fraud.",
            _ => $"Lin {n}, born {y - 30}, was charged in {y - 5}. {n} was charged in {y + 30} with fraud.",
        };
    }

    private static string EventNarrative(NotesEvent? notes, string n, DateOnly dob)
    {
        var y = dob.Year;
        return notes switch
        {
            NotesEvent.ChargedAtThree => $"{n} was charged by the Sample District Prosecutors Office in {y + 3} with fraud.",
            NotesEvent.ActsBeforeBirth => $"{n} defrauded investors between {y - 6} and {y - 3} and was indicted in {y + 1} with fraud.",
            NotesEvent.ConvictedAtTen => $"{n} was convicted in {y + 10} in a case linked with fraud.",
            NotesEvent.RelativeConviction => $"{n}'s father was convicted in {y - 5}. {n} was charged in {y + 30} with fraud.",
            NotesEvent.CompanyFounded => $"Sample Trading Co. was founded in {y - 10}. {n} was indicted in {y + 35} with fraud.",
            NotesEvent.ReviewDate => $"The record of {n} was last updated in {y + 5}. {n} was charged in {y + 40} with fraud.",
            NotesEvent.PersonsBirth => $"{n} was born in {y}. He was sentenced in {y + 28} for offences linked with fraud.",
            NotesEvent.LawByYear => $"{n} was charged in {y + 33} under the {y - 3} Securities and Exchange Act in a case linked with fraud.",
            NotesEvent.ThirtyAtEvent => $"{n} was convicted in {y + 30} in a case linked with fraud.",
            NotesEvent.FifteenAtEvent => $"{n} was arrested on {Long(dob.AddYears(15).AddDays(10))} in a case linked with fraud.",
            NotesEvent.LaterEventOnly => $"In {y + 2} his uncle was jailed; {n} was indicted in {y + 31} with fraud.",
            _ => $"{n} was charged by the Sample District Prosecutors Office with fraud.",
        };
    }

    private List<(RealShapeNews News, string Text)> NewsExport(RealShapeListed l, int i)
    {
        var on = new PartialDate(l.Variant.Dated is null ? r.Next(2016, 2026) : r.Next(2016, 2019), r.Next(1, 13), r.Next(1, 29));
        var first = l.Variant.Dated == DatedRole.ChildDefendant ? CourtRelease(l, on, ($"新聞資訊1_{l.Id}.txt", "")) : DailyArticle(l, on);
        if (i % 2 == 0) return [first];
        var later = new PartialDate(on.Year + 1 > 2026 ? 2026 : on.Year + 1, on.Month, on.Day);
        return [first, CourtRelease(l, later, ($"新聞資訊2_{l.Id}.txt", " 分享至 Facebook 分享至 Line"))];
    }

    private (RealShapeNews News, string Text) CourtRelease(RealShapeListed l, PartialDate on, (string Name, string Share) file)
    {
        var name = l.Person.Hant;
        var court = Pick(Courts);
        var title = $"{court}有關{on.Year - 1912}年度訴字第{r.Next(100, 999)}號被告{name}詐欺案件之新聞稿。";
        var text = string.Join('\n', $"名單資料編號：{l.Id}", $"公 告 日：{on.Year - 1911}.{on.Month:D2}.{on.Day:D2}{file.Share}",
            $"發布單位：{court}", $"標 題：{title}", "檔案下載：", $"{on.Year - 1911}{on.Month:D2}{on.Day:D2}新聞稿.pdf",
            $"本院審理被告{name}詐欺案件，今日宣判，判處{name}有期徒刑一年。") + "\n";
        return (new(file.Name, true, on, court, title, LegalStage.Convicted), text);
    }

    private (RealShapeNews News, string Text) DailyArticle(RealShapeListed l, PartialDate on)
    {
        var headline = $"{l.Person.City[..2]}詐欺案起訴";
        var body = ArticleBody(l.Variant.Dated, l.Person.Hant, l.Person.City[..2]);
        var text = string.Join('\n', $"名單資料編號：{l.Id}", "範例日報-社會,", headline, "王小明", $"{body.Length} 字",
            $"{on.Year} 年 {on.Month} 月 {on.Day} 日", "範例日報 (繁體)", "SMPL", "中文(繁體)", $"(c) {on.Year} Sample Daily. All rights reserved.",
            body, "Sample Provider Inc.", $"文件 SMPL{r.Next(100000, 999999)}", "UI 3.2.1") + "\n";
        return (new($"新聞資訊1_{l.Id}.txt", false, on, "範例日報 (繁體)", headline, LegalStage.Indicted), text);
    }

    private static string ArticleBody(DatedRole? dated, string name, string city) => $"〔記者王小明／{city}報導〕" + dated switch
    {
        DatedRole.ChildDirector or DatedRole.AdultDirector => $"{city}地方法院今天判決範例公司負責人林大華、董事{name}等4人各有期徒刑四月。",
        DatedRole.ChildVictim => $"林大華涉嫌以投資名義詐取款項，被害人{name}報案後，警方依詐欺罪嫌將林大華移送地檢署。",
        DatedRole.ChildJudge => $"{city}地方法院法官{name}今天宣判。",
        _ => $"{name}涉嫌以投資名義詐取款項，{city}地檢署偵查終結，今天依詐欺罪將{name}起訴。",
    };
}
