using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Synthetic;

public sealed partial class SyntheticCaseGenerator
{
    private static readonly string[] Numerals = ["一", "二", "三", "四", "五"];

    private sealed record Story(Listed Subject, LegalStage Stage, string Name, string Bracket, bool StatesGender, bool StatesBirth,
        string Other, bool Multi, bool SameSentence, string Term)
    {
        public string City => Subject.Person.City[..2];
    }

    private (LegalStage? Stage, PartialDate? Published, string? News) NewsOf(Listed l)
    {
        if (l.OnList) return (l.Kind == RecordKind.WantedList ? LegalStage.Wanted : null, null, null);
        var stage = Pick(a.Stages[l.Kind]);
        var published = new PartialDate(2025, r.Next(1, 13), r.Next(1, 29));
        return (stage, published, NewsFile(StoryOf(l, stage, published), published));
    }

    private string NewsFile(Story s, PartialDate published)
    {
        var (kind, city) = (s.Subject.Kind, s.City);
        var body = kind == RecordKind.CourtRuling && P(0.5) ? Judgment(s) : Article(s);
        var publisher = kind switch { RecordKind.News => "範例日報", RecordKind.PressRelease => $"{city}地方檢察署", _ => $"{city}地方法院" };
        return $"{r.Next(1, 99)}\n社會\n{city}詐欺案進度\n本報訊\n{body.Length} 字\n{published.Year} 年 {published.Month} 月 {published.Day} 日\n{publisher}\n{body}\n文件 SYN{r.Next(100000, 999999)}\n";
    }

    private Story StoryOf(Listed l, LegalStage stage, PartialDate published)
    {
        var (p, t) = (l.Person, a.Text[l.Kind]);
        var age = AgeAt(p.Dob, published) + (P(a.StatedAgeOffByOne) ? 1 : 0);
        var statesAge = P(t.Age);
        var statesGender = P(t.Gender);
        var statesBirth = P(t.BirthDate);
        if (statesAge) l.Tags.Add("text:age");
        if (statesGender) l.Tags.Add("text:gender");
        var masked = l.Kind == RecordKind.PressRelease && P(a.MaskedNameInRelease);
        if (masked) l.Tags.Add("text:masked-name");
        var name = masked ? Masked(p) : p.Hant;
        var bracket = Bracket(statesGender ? GenderWord(p.Gender) : null, statesAge ? age : null);
        var other = NewPerson().Hant;
        var multi = P(a.MultiPersonText);
        var sameSentence = multi && P(a.OtherInSameSentence);
        if (multi) l.Tags.Add(sameSentence ? "text:other-same-sentence" : "text:other-next-sentence");
        return new(l, stage, name, bracket, statesGender, statesBirth, other, multi, sameSentence, $"有期徒刑{Pick(Numerals)}年");
    }

    private static string Masked(Person p) => $"{p.SurnameHant}姓{(p.Gender == Gender.Male ? "男子" : "女子")}";

    private static string Bracket(string? gender, int? age) => (gender, age) switch
    {
        (not null, not null) => $"（{gender}，{age}歲）",
        (null, not null) => $"（{age}歲）",
        (not null, null) => $"（{gender}）",
        _ => "",
    };

    private string Judgment(Story s)
    {
        var (name, other, city, born) = (s.Name, s.Other, s.City, s.Subject.Person.Dob);
        var convicted = s.Stage == LegalStage.Convicted;
        var roc = s.StatesBirth ? $" 民國{born.Year - 1911}年{born.Month}月{born.Day}日生" : "";
        var gLine = s.StatesGender ? " " + GenderWord(s.Subject.Person.Gender) : "";
        var order = convicted ? $"{name}犯詐欺取財罪，處{s.Term}。" : $"{name}無罪。";
        var otherOrder = convicted ? $"{other}無罪。" : $"{other}犯詐欺取財罪，處{s.Term}。";
        s.Subject.Tags.Add("text:judgment");
        if (s.StatesBirth) s.Subject.Tags.Add("text:birth-date");
        return $"臺灣{city}地方法院刑事判決\n114年度訴字第{r.Next(100, 999)}號\n公訴人 臺灣{city}地方檢察署檢察官\n被告 {name}{gLine}{roc}\n住{city}市○○區○○路{r.Next(1, 99)}號\n"
            + (s.Multi ? $"被告 {other}\n" : "")
            + "上列被告因詐欺案件，經檢察官提起公訴，本院判決如下：\n主 文\n" + order + "\n" + (s.Multi ? otherOrder + "\n" : "")
            + $"理 由\n一、公訴意旨略以：被告{name}以虛偽交易詐取貨款。";
    }

    private static string Article(Story s)
    {
        var (sentence, otherOutcome) = Outcome(s);
        var head = s.Subject.Kind switch
        {
            RecordKind.News => $"〔本報記者／{s.City}報導〕",
            RecordKind.PressRelease => $"{s.City}地方檢察署新聞稿\n",
            _ => $"{s.City}地方法院新聞稿\n",
        };
        return head + sentence + (s.SameSentence ? $"，同案的{s.Other}{otherOutcome}。" : "。") + (s.Multi && !s.SameSentence ? $"同案被告{s.Other}{otherOutcome}。" : "");
    }

    private static (string Sentence, string OtherOutcome) Outcome(Story s)
    {
        var (name, who, city, term) = (s.Name, s.Name + s.Bracket, s.City, s.Term);
        return (s.Subject.Kind, s.Stage) switch
        {
            (RecordKind.News, LegalStage.Alleged) => ($"{who}涉嫌以投資名義向親友詐取款項，{city}市警察局日前將{name}約談到案，依詐欺罪嫌移送{city}地檢署偵辦", "亦遭約談"),
            (RecordKind.News, LegalStage.Indicted) => ($"{who}涉嫌提供人頭帳戶協助洗錢，{city}地檢署偵查終結，今天依洗錢防制法將{name}起訴", "則獲不起訴處分"),
            (RecordKind.News, LegalStage.Convicted) => ($"{who}涉嫌侵占公司貨款，{city}地方法院今天依業務侵占罪判處{name}{term}", "則獲判無罪"),
            (RecordKind.News, _) => ($"{who}被控詐取工程款，{city}地方法院審理後認為罪證不足，判決{name}無罪", $"則被判處{term}"),
            (RecordKind.PressRelease, LegalStage.Alleged) => ($"本署指揮{city}市政府警察局偵辦詐欺集團案，今日搜索{who}住處，並將{name}拘提到案，全案持續偵辦中", "亦經拘提到案"),
            (RecordKind.PressRelease, LegalStage.Indicted) => ($"本署偵辦{who}涉嫌詐欺案件，業已偵查終結，認{name}犯罪嫌疑重大，依刑法詐欺取財罪嫌提起公訴", "因罪嫌不足，予以不起訴處分"),
            (RecordKind.PressRelease, _) => ($"本署偵辦{who}被訴背信案件，業已偵查終結，因犯罪嫌疑不足，對{name}為不起訴處分", "則經提起公訴"),
            (_, LegalStage.Convicted) => ($"本院審理{who}詐欺案件，今日宣判，判處{name}{term}", "則獲判無罪"),
            _ => ($"本院審理{who}被訴洗錢案件，今日宣判，{name}無罪", $"則被判處{term}"),
        };
    }

    private static int AgeAt(PartialDate dob, PartialDate at) =>
        at.Year - dob.Year - ((at.Month!.Value, at.Day!.Value).CompareTo((dob.Month!.Value, dob.Day!.Value)) < 0 ? 1 : 0);
}
